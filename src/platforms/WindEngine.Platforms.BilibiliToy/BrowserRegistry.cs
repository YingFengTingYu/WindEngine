#nullable enable annotations
using WindEngine.App.Storage;

namespace WindEngine.Platforms.BilibiliToy;

public sealed class BrowserRegistry(IBrowserBridge bridge) : IRegistry
{
    private readonly TextRegistry settings = new(
        name => bridge.ReadSetting("settings/" + name),
        (name, value) => bridge.WriteSetting("settings/" + name, value));

    public bool? GetBool(string name) => settings.GetBool(name);
    public int? GetInt(string name) => settings.GetInt(name);
    public double? GetDouble(string name) => settings.GetDouble(name);
    public string? GetString(string name) => settings.GetString(name);
    public void SetBool(string name, bool value) => settings.SetBool(name, value);
    public void SetInt(string name, int value) => settings.SetInt(name, value);
    public void SetDouble(string name, double value) => settings.SetDouble(name, value);
    public void SetString(string name, string value) => settings.SetString(name, value);
    public bool Flush() => true;
}
