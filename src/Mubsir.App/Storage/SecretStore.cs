using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mubsir.Core.Logging;
using Mubsir.Core.Policy;
using Mubsir.Core.Setup;

namespace Mubsir.App.Storage;

internal sealed class SecretStore
{
    private readonly object _gate = new();
    private readonly string _path;
    private readonly IEventLog _log;
    private Dictionary<string, string> _values;

    public SecretStore(IEventLog log, string? path = null)
    {
        _log = log;
        _path = path ?? AppPaths.SecretsFile;
        _values = Load();
    }

    public string? Get(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        lock (_gate)
        {
            return _values.TryGetValue(Normalize(name), out string? v) && !string.IsNullOrWhiteSpace(v) ? v : null;
        }
    }

    public void Set(string name, string? value)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("A secret needs a name.", nameof(name));
        }

        lock (_gate)
        {
            var next = new Dictionary<string, string>(_values, StringComparer.Ordinal);
            if (string.IsNullOrWhiteSpace(value))
            {
                next.Remove(Normalize(name));
            }
            else
            {
                next[Normalize(name)] = value.Trim();
            }

            Dpapi.WriteFile(_path, JsonSerializer.Serialize(next, StorageJson.Default.DictionaryStringString));
            _values = next;
        }
    }

    /// <summary>Scrub both recognized credentials and exact locally saved keys without exposing the keys.</summary>
    public string RedactForCloud(string text)
    {
        lock (_gate)
        {
            return Redactor.RedactCredentials(text, _values.Values);
        }
    }

    public bool Has(string name) => Get(name) is not null;

    /// <summary>Which of the three service keys are saved.</summary>
    public KeysHeld Held() => new(Has(SecretNames.Anthropic), Has(SecretNames.Fish), Has(SecretNames.Gemini));

    private static string Normalize(string name) => name.Trim().ToLowerInvariant();

    private Dictionary<string, string> Load()
    {
        try
        {
            string? json = Dpapi.ReadFile(_path);
            if (json is null)
            {
                return new Dictionary<string, string>(StringComparer.Ordinal);
            }

            var parsed = JsonSerializer.Deserialize(json, StorageJson.Default.DictionaryStringString);
            return parsed is null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(parsed.Where(kv => !string.IsNullOrWhiteSpace(kv.Key)).ToDictionary(kv => Normalize(kv.Key), kv => kv.Value), StringComparer.Ordinal);
        }
        catch (Exception e) when (e is CryptographicException or JsonException or IOException or UnauthorizedAccessException)
        {
            _log.Failure("secrets_load", e);
            AtomicFile.QuarantineQuietly(_path);
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class StorageJson : JsonSerializerContext;
