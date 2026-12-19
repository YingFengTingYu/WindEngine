using WindEngine.App.Storage;

namespace WindEngine.Platforms.iOS.Legacy;

internal sealed class AppleRegistry : IRegistry
{
    readonly Lock gate = new();
    T WithDefaults<T>(string name, Func<nint, nint, T> read)
    {
        ArgumentNullException.ThrowIfNull(name);
        lock (gate)
        {
            using var pool = new AutoreleasePool();
            return read(NSUserDefaults.StandardUserDefaults(), ObjC.String(name));
        }
    }
    public string? GetString(string name) => WithDefaults(name, static (p, k) =>
    {
        nint v = NSUserDefaults.ObjectForKey(p, k);
        return NSObject.IsKindOfClass(v, Class("NSString")) != 0 ? ObjC.Text(v) : null;
    });
    public bool? GetBool(string name) => WithDefaults<bool?>(name, static (p, k) => NSUserDefaults.ObjectForKey(p, k) == 0 ? null : NSUserDefaults.BoolForKey(p, k) != 0);
    public int? GetInt(string name) => WithDefaults<int?>(name, static (p, k) => NSUserDefaults.ObjectForKey(p, k) == 0 ? null : (int)NSUserDefaults.IntegerForKey(p, k));
    public double? GetDouble(string name) => WithDefaults<double?>(name, static (p, k) => NSUserDefaults.ObjectForKey(p, k) == 0 ? null : NSUserDefaults.DoubleForKey(p, k));
    public void SetString(string name, string value) => WithDefaults(name, (p, k) => { NSUserDefaults.SetObject(p, ObjC.String(value ?? ""), k); return true; });
    public void SetBool(string name, bool value) => WithDefaults(name, (p, k) => { NSUserDefaults.SetBool(p, (byte)(value ? 1 : 0), k); return true; });
    public void SetInt(string name, int value) => WithDefaults(name, (p, k) => { NSUserDefaults.SetInteger(p, value, k); return true; });
    public void SetDouble(string name, double value) => WithDefaults(name, (p, k) => { NSUserDefaults.SetDouble(p, value, k); return true; });
}
