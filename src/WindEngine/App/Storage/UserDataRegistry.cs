#nullable enable annotations
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WindEngine.App.Storage;

/// <summary>Reads a snapshot of the game's settings. Each write merges one key into
/// the latest committed document and refreshes this instance's snapshot.</summary>
public sealed class UserDataRegistry : IRegistry
{
    internal const string FileName = "settings.json";
    private const string BackupName = "settings.json.bak";
    // Virtual stores may have several wrappers for the same physical save.
    private static readonly SystemLock writers = new();
    private readonly GameUserData storage;
    private readonly IRegistry? previous;
    private readonly SystemLock gate = new();
    private JsonObject values;

    public UserDataRegistry(GameUserData storage, IRegistry? previous = null)
    {
        this.storage = storage ?? throw new ArgumentNullException(nameof(storage));
        this.previous = previous;
        lock (writers) values = Load(out _, out _);
    }

    private static JsonObject? Parse(byte[]? bytes)
    {
        if (bytes == null) return null;
        try
        {
#if NETSTANDARD2_1
            // The portable JSON package uses a different Span assembly identity on classic Mono.
            using var input = new MemoryStream(bytes, writable: false);
            var document = JsonNode.Parse(input) as JsonObject;
#else
            var document = JsonNode.Parse(bytes) as JsonObject;
#endif
            ValidateText(document);
            return document;
        }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException) { return null; }
    }

    // JsonNode parses strings lazily. Decode keys and values now, while a corrupt
    // document can still be replaced by the backup, including fields we don't use.
    private static void ValidateText(JsonNode? node)
    {
        // Desktop nodes expose enumerable children. The phone JSON port decodes
        // the complete tree during Parse and has no public child enumerators.
        if (node is IEnumerable<KeyValuePair<string, JsonNode?>> obj)
        {
            foreach (var pair in obj) ValidateText(pair.Value);
        }
        else if (node is IEnumerable<JsonNode?> array)
        {
            foreach (var item in array) ValidateText(item);
        }
        else if (node is JsonValue value)
        {
            value.TryGetValue<string>(out _);
        }
    }

    private JsonObject Load(out byte[]? bytes, out bool corrupt)
    {
        bytes = storage.Read(FileName);
        var parsed = Parse(bytes);
        corrupt = bytes != null && parsed == null;
        if (corrupt && storage is DirectoryUserData)
            parsed = Parse(storage.Read(BackupName));
        return parsed ?? new JsonObject();
    }

    private T? Read<T>(string key) where T : struct
    {
        lock (gate) return values[key] is JsonValue node && node.TryGetValue<T>(out var result) ? result : null;
    }

    public bool? GetBool(string key) => Read<bool>(key) ?? previous?.GetBool(key);
    public int? GetInt(string key) => Read<int>(key) ?? previous?.GetInt(key);
    public double? GetDouble(string key) => Read<double>(key) ?? previous?.GetDouble(key);
    public string? GetString(string key)
    {
        lock (gate)
            if (values[key] is JsonValue node && node.TryGetValue<string>(out var result)) return result;
        return previous?.GetString(key);
    }

    public void SetBool(string key, bool value) => Set(key, JsonValue.Create(value));
    public void SetInt(string key, int value) => Set(key, JsonValue.Create(value));
    public void SetDouble(string key, double value) => Set(key, JsonValue.Create(value));
    public void SetString(string key, string value) => Set(key, JsonValue.Create(value));

    private void Set(string key, JsonNode? value)
    {
        lock (writers)
        {
            using var lease = (storage as DirectoryUserData)?.LockSettings();
            var next = Load(out var bytes, out bool corrupt);
            next[key] = value;
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream)) next.WriteTo(writer);

            // A read alone never changes the user's files. If preservation fails, leave
            // both the original and the in-memory snapshot untouched.
            if (corrupt)
                storage.Write($"settings.corrupt-{Guid.NewGuid():N}.json", bytes!);
            else if (bytes != null && storage is DirectoryUserData)
                storage.Write(BackupName, bytes);
            storage.Write(FileName, stream.GetBuffer().AsSpan(0, checked((int)stream.Length)));
            lock (gate) values = next;
        }
    }
}
