using Mubsir.Core.Speech;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Mubsir.Core.Common;
using Mubsir.Core.Config;
using Mubsir.Core.Cost;
using Mubsir.Core.Logging;
using Mubsir.Core.Policy;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace Mubsir.App.Speech;

/// <summary>
/// Fish Audio's voice. It never leaves the user in silence: any failure returns false and the free Windows voice
/// speaks instead. After a failure it rests, and a key that's wrong or out of credit rests until it's changed.
/// </summary>
internal sealed class FishVoice(
    SecretStore secrets,
    SettingsProvider settings,
    IEventLog log,
    CostLedger? ledger = null,
    Action? onCostRecorded = null,
    FishVoiceCache? cache = null,
    HttpMessageHandler? handler = null) : IDisposable, ISentenceVoice
{
    private const string Endpoint = "https://api.fish.audio/v1/tts";
    private const int MaxChars = 2000;

    /// <summary>Fish offers this for free for now. Once it stops, the paid one is used if the account has credit.</summary>
    private const string FreeModel = "s2.1-pro-free";
    private const string PaidModel = "s2.1-pro";

    /// <summary>What's been heard is kept, so hearing a page again is free. About 16 hours of listening.</summary>
    private const long BookCacheBytes = 500L * 1024 * 1024;
    private static readonly TimeSpan SampleTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan FirstAudioTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan WholeAudioTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RestAfterFailure = TimeSpan.FromSeconds(60);

    private readonly HttpClient _http = new(handler ?? new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly List<ReadySentence> _ready = [];
    private bool _freeModelGone;
    private readonly FishVoiceCache _cache = cache ?? new FishVoiceCache(log);
    private readonly FishVoiceCache _bookCache = new(log, AppPaths.VoiceCacheDir + "-books", BookCacheBytes, BookCacheBytes * 9 / 10, MaxChars);
    private readonly object _gate = new();
    private CancellationTokenSource _stop = new();
    private readonly SentencePlayer _out = new(log, "fish");
    private DateTime _restUntil = DateTime.MinValue;
    private string? _rejectedKey;

    /// <summary>Set once when the key stops working, so the user can be told why the voice changed.</summary>
    public event Action<int>? KeyRejected;

    public bool HasKey => !string.IsNullOrWhiteSpace(secrets.Get(SecretNames.Fish));

    /// <summary>Plays a voice's public sample. It needs no key and costs nothing. False means the user stopped it.</summary>
    public async Task<bool> PlaySampleAsync(string url, TimeSpan most, CancellationToken ct)
    {
        CancellationToken stopped;
        lock (_gate)
        {
            stopped = _stop.Token;
        }

        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(stopped, ct);
            linked.CancelAfter(SampleTimeout);
            byte[] sample = await _http.GetByteArrayAsync(url, linked.Token).ConfigureAwait(false);
            await _out.PlayAsync(sample, "audio/mpeg", () => { }, most, stopped).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stopped.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            log.Fail(LogKind.Speech, "fish_sample_" + MetaLog.Code(e));
        }

        return !stopped.IsCancellationRequested;
    }

    /// <summary>Fish speaks Arabic only. English has its own free voice.</summary>
    public bool CanSpeak(bool isBook, Lang lang)
    {
        MubsirSettings s = settings.Settings;
        bool bookOff = isBook && !s.ReadArabicBooksWithFish;
        if (lang != Lang.Arabic || !s.UseFishVoice || s.PrivateMode || s.MubsirPaused || !settings.Profile.CloudConsentGiven || bookOff || DateTime.UtcNow < _restUntil)
        {
            return false;
        }

        string? key = secrets.Get(SecretNames.Fish);
        return key is not null && key != _rejectedKey;
    }

    /// <summary>True if the sentence was heard, or was stopped by the user. False if another voice should say it.</summary>
    public async Task<bool> SpeakAsync(string text, Lang lang, int rate, Action started, bool isBook)
    {
        string? key = secrets.Get(SecretNames.Fish);
        if (key is null || string.IsNullOrWhiteSpace(text) || text.Length > MaxChars || !CanSpeak(isBook, lang) || !SafeToSpeak(text))
        {
            return false;
        }

        CancellationToken stopped;
        lock (_gate)
        {
            stopped = _stop.Token;
        }

        double speed = Math.Clamp(0.5 + (rate / 100.0), 0.5, 2.0);
        string voice = VoiceFor();
        FishVoiceCache store = isBook ? _bookCache : _cache;
        bool canCache = !settings.Settings.PrivateMode && text.Length <= store.Limit;

        if (canCache && store.TryGet(text, voice, speed, out byte[] cachedAudio))
        {
            try
            {
                return await _out.PlayAsync(cachedAudio, "audio/mpeg", started, TimeSpan.FromSeconds(30) + TimeSpan.FromMilliseconds(text.Length * 250L), stopped).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stopped.IsCancellationRequested)
            {
                return true;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                log.Fail(LogKind.Speech, "fish_cached_play_" + MetaLog.Code(e));
                // Fall back to fetching if playing from cache failed
            }
        }

        try
        {
            byte[]? audio = await TakeReadyAsync(text, lang, isBook, stopped).ConfigureAwait(false)
                ?? await FetchAsync(key, text, rate, voice, speed, store, canCache, stopped).ConfigureAwait(false);
            return audio is not null
                && await _out.PlayAsync(audio, "audio/mpeg", started, TimeSpan.FromSeconds(30) + TimeSpan.FromMilliseconds(text.Length * 250L), stopped).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stopped.IsCancellationRequested)
        {
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            log.Fail(LogKind.Speech, "fish_" + MetaLog.Code(e));
            _restUntil = DateTime.UtcNow + RestAfterFailure;
            return false;
        }
    }

    /// <summary>
    /// Gets the next sentences' audio while this one plays, so there's no pause. At most two are ever ready, so
    /// stopping costs at most those, and they're saved, so hearing them later is free.
    /// </summary>
    public void GetReady(string text, Lang lang, int rate, bool isBook)
    {
        string? key = secrets.Get(SecretNames.Fish);
        if (key is null || string.IsNullOrWhiteSpace(text) || text.Length > MaxChars || !CanSpeak(isBook, lang) || !SafeToSpeak(text))
        {
            return;
        }

        double speed = Math.Clamp(0.5 + (rate / 100.0), 0.5, 2.0);
        string voice = VoiceFor();
        FishVoiceCache store = isBook ? _bookCache : _cache;
        bool canCache = text.Length <= store.Limit;
        if (canCache && store.Has(text, voice, speed))
        {
            return;
        }

        CancellationToken stopped;
        lock (_gate)
        {
            if (_ready.Exists(r => r.Text == text && r.IsBook == isBook))
            {
                return;
            }

            if (_ready.Count >= SpeechAhead.Sentences)
            {
                _ready.RemoveAt(0);
            }

            stopped = _stop.Token;
            _ready.Add(new ReadySentence(text, lang, isBook, FetchQuietlyAsync(key, text, rate, voice, speed, store, canCache, stopped)));
        }
    }

    private async Task<byte[]?> FetchQuietlyAsync(string key, string text, int rate, string voice, double speed, FishVoiceCache store, bool canCache, CancellationToken stopped)
    {
        try
        {
            return await FetchAsync(key, text, rate, voice, speed, store, canCache, stopped).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            return null;
        }
    }

    private async Task<byte[]?> TakeReadyAsync(string text, Lang lang, bool isBook, CancellationToken stopped)
    {
        ReadySentence? ready = null;
        lock (_gate)
        {
            int at = _ready.FindIndex(r => r.Text == text && r.Lang == lang && r.IsBook == isBook);
            if (at >= 0)
            {
                ready = _ready[at];
                _ready.RemoveRange(0, at + 1);
            }
        }

        return ready is null ? null : await ready.Audio.WaitAsync(stopped).ConfigureAwait(false);
    }

    private async Task<byte[]?> FetchAsync(string key, string text, int rate, string voice, double speed, FishVoiceCache store, bool canCache, CancellationToken stopped)
    {
        if (settings.Settings.PrivateMode || settings.Settings.MubsirPaused || !settings.Profile.CloudConsentGiven || !SafeToSpeak(text))
        {
            return null;
        }

        using var firstAudio = CancellationTokenSource.CreateLinkedTokenSource(stopped);
        firstAudio.CancelAfter(FirstAudioTimeout);
        bool free = !Volatile.Read(ref _freeModelGone);
        HttpResponseMessage response = await SendAsync(key, text, rate, voice, free ? FreeModel : PaidModel, firstAudio.Token).ConfigureAwait(false);
        if (free && !response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.Unauthorized)
        {
            // The free model may end or be busy. If it's just busy, the next sentence tries it again.
            if (response.StatusCode != HttpStatusCode.TooManyRequests)
            {
                Volatile.Write(ref _freeModelGone, true);
            }

            log.Fail(LogKind.Speech, "fish_free_" + (int)response.StatusCode);
            response.Dispose();
            free = false;
            if (settings.Settings.PrivateMode || settings.Settings.MubsirPaused || !settings.Profile.CloudConsentGiven || !SafeToSpeak(text))
            {
                return null;
            }
            response = await SendAsync(key, text, rate, voice, PaidModel, firstAudio.Token).ConfigureAwait(false);
        }

        using HttpResponseMessage answer = response;
        if (!answer.IsSuccessStatusCode)
        {
            Rest(key, answer.StatusCode);
            return null;
        }

        firstAudio.CancelAfter(WholeAudioTimeout);
        using var audio = new MemoryStream();
        await answer.Content.CopyToAsync(audio, firstAudio.Token).ConfigureAwait(false);
        if (audio.Length == 0)
        {
            Rest(key, HttpStatusCode.NoContent);
            return null;
        }

        // Only the paid model costs anything.
        if (!free)
        {
            ledger?.AddFishVoice(System.Text.Encoding.UTF8.GetByteCount(text));
            onCostRecorded?.Invoke();
        }

        byte[] bytes = audio.ToArray();
        if (canCache)
        {
            store.Put(text, voice, speed, bytes);
        }

        return bytes;
    }

    private async Task<HttpResponseMessage> SendAsync(string key, string text, int rate, string voice, string model, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Headers.TryAddWithoutValidation("model", model);
        request.Content = new StringContent(Body(text, rate, voice), System.Text.Encoding.UTF8, "application/json");
        return await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
    }

    private bool SafeToSpeak(string text) => secrets.RedactForCloud(text) == text && Redactor.Redact(text) == text;

    private string VoiceFor() => settings.Settings.FishVoiceIdArabic ?? VoiceCatalog.Default.Id;

    private sealed record ReadySentence(string Text, Lang Lang, bool IsBook, Task<byte[]?> Audio);

    public void Stop()
    {
        CancellationTokenSource old;
        lock (_gate)
        {
            old = _stop;
            _stop = new CancellationTokenSource();
            _ready.Clear();
        }

        // Not disposed: a sentence starting right now may still be linking to its token.
        old.Cancel();
        _out.Stop();
    }

    public void Dispose()
    {
        Stop();
        _out.Dispose();
        _http.Dispose();
    }

    private static string Body(string text, int rate, string? voice)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("text", text);
            json.WriteString("format", "mp3");
            json.WriteString("latency", "balanced");
            if (!string.IsNullOrWhiteSpace(voice))
            {
                json.WriteString("reference_id", voice);
            }

            json.WriteStartObject("prosody");
            json.WriteNumber("speed", Math.Clamp(0.5 + (rate / 100.0), 0.5, 2.0));
            json.WriteEndObject();
            json.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }

    private void Rest(string key, HttpStatusCode status)
    {
        int code = (int)status;
        log.Fail(LogKind.Speech, "fish_http_" + code);
        if (code is 401 or 402 or 403)
        {
            bool first = _rejectedKey != key;
            _rejectedKey = key;
            if (first)
            {
                KeyRejected?.Invoke(code);
            }
        }
        else
        {
            _restUntil = DateTime.UtcNow + RestAfterFailure;
        }
    }
}
