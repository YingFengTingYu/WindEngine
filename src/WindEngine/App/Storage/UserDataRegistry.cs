#nullable enable annotations
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WindEngine.App.Storage;

/// <summary>Game settings stored as one small file, with optional reads from a previous platform registry.</summary>
public sealed class UserDataRegistry : IRegistry
{
    internal const string FileName = "settings.json";
    private readonly GameUserData storage;
    private readonly IRegistry? previous;
    private readonly JsonObject values;
    private readonly SystemLock gate = new();

    public UserDataRegistry(GameUserData storage, IRegistry? previous = null)
    {
        this.storage = storage;
        this.previous = previous;
        byte[]? bytes = storage.Read(FileName);
        try
        {
#if NETSTANDARD2_1
            // The portable JSON package uses a different Span assembly identity on classic Mono.
            using var input = bytes == null ? null : new MemoryStream(bytes, writable: false);
            values = input == null ? new() : JsonNode.Parse(input) as JsonObject ?? new();
#else
            values = bytes == null ? new() : JsonNode.Parse(bytes) as JsonObject ?? new();
#endif
        }
        catch (JsonException) { values = new(); }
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
        lock (gate) return values[key] is JsonValue node && node.TryGetValue<string>(out var result) ? result : previous?.GetString(key);
    }

    public void SetBool(string key, bool value) => Set(key, JsonValue.Create(value));
    public void SetInt(string key, int value) => Set(key, JsonValue.Create(value));
    public void SetDouble(string key, double value) => Set(key, JsonValue.Create(value));
    public void SetString(string key, string value) => Set(key, JsonValue.Create(value));

    private void Set(string key, JsonNode? value)
    {
        lock (gate)
        {
            bool present = values.TryGetPropertyValue(key, out var old);
            values[key] = value;
            try
            {
                using var stream = new MemoryStream();
                using (var writer = new Utf8JsonWriter(stream)) values.WriteTo(writer);
                storage.Write(FileName, stream.GetBuffer().AsSpan(0, checked((int)stream.Length)));
            }
            catch
            {
                if (present) values[key] = old;
                else values.Remove(key);
                throw;
            }
        }
    }
}
