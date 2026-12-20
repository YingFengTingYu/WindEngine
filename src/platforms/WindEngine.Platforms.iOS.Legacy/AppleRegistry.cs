using WindEngine.App.Storage;

namespace WindEngine.Platforms.iOS.Legacy;

internal sealed class AppleRegistry() : TextRegistry(Read, Write)
{
    private static string? Read(string name)
    {
        using var pool = new AutoreleasePool();
        nint value = NSUserDefaults.ObjectForKey(NSUserDefaults.StandardUserDefaults(), ObjC.String("wind.settings." + name));
        return value != 0 && NSObject.IsKindOfClass(value, Class("NSString")) != 0 ? ObjC.Text(value) : null;
    }

    private static void Write(string name, string value)
    {
        using var pool = new AutoreleasePool();
        NSUserDefaults.SetObject(NSUserDefaults.StandardUserDefaults(), ObjC.String(value), ObjC.String("wind.settings." + name));
    }
}
