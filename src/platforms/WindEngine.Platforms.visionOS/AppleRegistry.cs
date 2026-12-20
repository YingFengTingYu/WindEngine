using Foundation;
using WindEngine.App.Storage;

namespace WindEngine.Platforms.visionOS;

// The visionOS workload exposes string arrays through its generated defaults bindings.
internal sealed class AppleRegistry() : TextRegistry(Read, Write)
{
    private static string? Read(string name) =>
        NSUserDefaults.StandardUserDefaults.StringArrayForKey("wind.settings." + name) is [var value] ? value : null;

    private static void Write(string name, string value) =>
        NSUserDefaults.StandardUserDefaults.SetObjectForKey(NSArray.FromStrings(new[] { value }), "wind.settings." + name);
}
