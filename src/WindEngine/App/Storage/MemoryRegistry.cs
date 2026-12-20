namespace WindEngine.App.Storage;

/// <summary>Instance-local preferences for tests and hosts without persistent storage.</summary>
public sealed class MemoryRegistry : IRegistry
{
    private readonly Dictionary<string, object> values = new(StringComparer.Ordinal);

    private T? Read<T>(string name) where T : struct
    {
        lock (values) return values.TryGetValue(name, out var value) && value is T typed ? typed : null;
    }

    private void Set(string name, object value)
    {
        lock (values) values[name] = value;
    }

    public bool? GetBool(string name) => Read<bool>(name);
    public int? GetInt(string name) => Read<int>(name);
    public double? GetDouble(string name) => Read<double>(name);
    public string? GetString(string name)
    {
        lock (values) return values.TryGetValue(name, out var value) ? value as string : null;
    }

    public void SetBool(string name, bool value) => Set(name, value);
    public void SetInt(string name, int value) => Set(name, value);
    public void SetDouble(string name, double value) => Set(name, value);
    public void SetString(string name, string value) => Set(name, value);
    public bool Flush() => true;
}
