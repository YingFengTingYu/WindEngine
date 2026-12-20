using Tizen.Applications;
using WindEngine.App.Storage;

namespace WindEngine.Platforms.Tizen;

internal sealed class TizenRegistry : IRegistry
{
    private static object? Read<T>(string name)
    {
        if (!Preference.Contains(name)) return null;
        try { return Preference.Get<T>(name); }
        catch (KeyNotFoundException) { return null; }
        catch (ArgumentException) { return null; } // The stored value has a different type.
    }

    public bool? GetBool(string name) => (bool?)Read<bool>(name);
    public int? GetInt(string name) => (int?)Read<int>(name);
    public double? GetDouble(string name) => (double?)Read<double>(name);
    public string? GetString(string name) => (string?)Read<string>(name);

    public void SetBool(string name, bool value) => Preference.Set(name, value);
    public void SetInt(string name, int value) => Preference.Set(name, value);
    public void SetDouble(string name, double value) => Preference.Set(name, value);
    public void SetString(string name, string value) => Preference.Set(name, value);
}
