using Foundation;
using WindEngine.App.Storage;

#if MACCATALYST
namespace WindEngine.Platforms.MacCatalyst;
#elif MACOS
namespace WindEngine.Platforms.macOS;
#elif TVOS
namespace WindEngine.Platforms.tvOS;
#else
namespace WindEngine.Platforms.iOS;
#endif

public sealed class AppleRegistry : IRegistry
{
    private const string Prefix = "wind.settings.";
    private readonly NSUserDefaults defaults = NSUserDefaults.StandardUserDefaults;

    // The typed NSUserDefaults getters coerce strings and return zero for missing keys.
    // Inspect the stored property list value instead.
    public bool? GetBool(string name) =>
        defaults[Prefix + name] is NSNumber { ObjCType: "c" or "B" } value ? value.BoolValue : null;

    public int? GetInt(string name) =>
        defaults[Prefix + name] is NSNumber { ObjCType: "s" or "i" or "l" or "q", Int64Value: >= int.MinValue and <= int.MaxValue } value
            ? value.Int32Value : null;

    public double? GetDouble(string name) =>
        defaults[Prefix + name] is NSNumber { ObjCType: "d" or "f" } value ? value.DoubleValue : null;

    public string? GetString(string name) => (defaults[Prefix + name] as NSString)?.ToString();

    public void SetBool(string name, bool value) => defaults.SetBool(value, Prefix + name);
    public void SetInt(string name, int value) => defaults.SetInt(value, Prefix + name);
    public void SetDouble(string name, double value) => defaults.SetDouble(value, Prefix + name);
    public void SetString(string name, string value) => defaults.SetString(value, Prefix + name);
}
