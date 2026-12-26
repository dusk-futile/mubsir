using System.Runtime.CompilerServices;
using Mubsir.Core.Agent;
using Mubsir.Core.Chat;
using Mubsir.Core.Common;
using Mubsir.Core.Config;
using Mubsir.Core.Policy;

namespace Mubsir.Core.Tests.Agent;

public sealed class PrivacyBrainTests
{
    private static readonly BrainSessionOptions Options = new(BrainMode.Agent, "System prompt", "Profile", [], false, Lang.English);

    [Fact]
    public async Task Consent_is_required_before_any_provider_session_or_request()
    {
        var provider = new FakeBrain();
        var gate = new PrivacyBrain(provider, () => false, s => s, (_, _, _) => Task.FromResult(true));
        await using IBrainSession session = gate.StartSession(Options);
        BrainEvent[] events = await Send(session, new UserTurn("hello", null, null));
        Assert.IsType<BrainFailed>(Assert.Single(events));
        Assert.Equal(0, provider.StartCount);
        Assert.Empty(provider.Inputs);
    }

    [Fact]
    public async Task Known_and_labelled_credentials_are_removed_from_every_text_input()
    {
        const string token = "fake-secret-for-regression-tests";
        var provider = new FakeBrain();
        var gate = new PrivacyBrain(provider, () => true, s => Redactor.RedactCredentials(s, [token]), (_, _, _) => Task.FromResult(false));
        await using IBrainSession session = gate.StartSession(Options with { ProfileBlock = token });
        await Send(session, new UserTurn("password: 'dummy passphrase'", "Clipboard: " + token, null));
        await Send(session, new ToolResults([new ToolResult("id", "value " + token)]));
        Assert.DoesNotContain(token, provider.Options!.ProfileBlock, StringComparison.Ordinal);
        var sent = Assert.IsType<UserTurn>(provider.Inputs[0]);
        Assert.DoesNotContain("dummy passphrase", sent.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(token, sent.ScreenContextText!, StringComparison.Ordinal);
        var results = Assert.IsType<ToolResults>(provider.Inputs[1]);
        Assert.DoesNotContain(token, Assert.Single(results.Results).Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Each_image_is_individually_approved_and_revocation_blocks_later_requests()
    {
        bool allowed = true;
        int approvals = 0;
        var provider = new FakeBrain();
        var gate = new PrivacyBrain(provider, () => allowed, s => s, (_, _, _) => Task.FromResult(++approvals == 1));
        await using IBrainSession session = gate.StartSession(Options);
        byte[] image = [1, 2, 3];
        await Send(session, new UserTurn("photo", null, image));
        Assert.NotSame(image, Assert.IsType<UserTurn>(Assert.Single(provider.Inputs)).JpegImage);
        BrainEvent[] denied = await Send(session, new UserTurn("other photo", null, [4]));
        Assert.IsType<BrainFailed>(Assert.Single(denied));
        Assert.Single(provider.Inputs);
        Assert.Equal(2, approvals);
        allowed = false;
        Assert.IsType<BrainFailed>(Assert.Single(await Send(session, new ToolResults([]))));
        Assert.Single(provider.Inputs);
    }

    [Fact]
    public void Text_redaction_keeps_ordinary_contact_addresses_but_hides_labeled_secrets()
    {
        Assert.Equal("Email person@example.com", Redactor.RedactCredentials("Email person@example.com"));
        Assert.Equal("[credential]", Redactor.RedactCredentials("password: 'a test secret'"));
        Assert.Equal("[credential]", Redactor.RedactCredentials("Authorization: Bearer fake-test-token-12345"));
        Assert.Contains("[code]", Redactor.RedactCredentials("verification code 123456"), StringComparison.Ordinal);
        Assert.Contains("[credential]", Redactor.RedactCredentials("api key: fake-test-key"), StringComparison.Ordinal);
    }

    [Fact]
    public void Secure_defaults_apply_to_new_and_older_settings_without_an_explicit_choice()
    {
        Assert.False(new MubsirSettings().AllowCloudImages);
        Assert.True(new MubsirSettings().EncryptSessions);
        MubsirSettings old = SettingsSerializer.DeserializeSettings("{}");
        Assert.True(old.EncryptSessions);
        Assert.False(old.AllowCloudImages);
        Assert.False(SettingsSerializer.DeserializeSettings("{\"encryptSessions\":false}").EncryptSessions);
    }

    [Theory]
    [InlineData(ChatSite.ChatGpt, "https://chatgpt.com/", true)]
    [InlineData(ChatSite.Gemini, "https://gemini.google.com/app", true)]
    [InlineData(ChatSite.ChatGpt, "https://chatgpt.com.example.com/", false)]
    [InlineData(ChatSite.ChatGpt, "http://chatgpt.com/", false)]
    [InlineData(ChatSite.ChatGpt, null, false)]
    [InlineData(ChatSite.Gemini, "https://gemini.google.com@other.example.com/", false)]
    public void Browser_chat_requires_exact_known_https_destination(ChatSite site, string? url, bool expected) =>
        Assert.Equal(expected, ChatRouting.IsTrustedDestination(site, url));

    private static async Task<BrainEvent[]> Send(IBrainSession session, BrainInput input)
    {
        var events = new List<BrainEvent>();
        await foreach (BrainEvent ev in session.SendAsync(input, CancellationToken.None))
        {
            events.Add(ev);
        }
        return events.ToArray();
    }

    private sealed class FakeBrain : IBrain, IBrainSession
    {
        public int StartCount { get; private set; }
        public BrainSessionOptions? Options { get; private set; }
        public List<BrainInput> Inputs { get; } = [];

        public IBrainSession StartSession(BrainSessionOptions options)
        {
            StartCount++;
            Options = options;
            return this;
        }

        public async IAsyncEnumerable<BrainEvent> SendAsync(BrainInput input, [EnumeratorCancellation] CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Inputs.Add(input);
            await Task.Yield();
            yield return new TurnCompleted("end_turn");
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
