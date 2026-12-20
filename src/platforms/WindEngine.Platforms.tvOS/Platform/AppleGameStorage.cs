using WindEngine.App.Storage;
using Foundation;

namespace WindEngine.Platforms.tvOS.Platform;

internal static class AppleGameStorage
{
    internal static GameStorage Create()
    {
        var files = NSFileManager.DefaultManager;
        string cache = files.GetUrls(NSSearchPathDirectory.CachesDirectory, NSSearchPathDomain.User)[0].Path;
        var defaults = NSUserDefaults.StandardUserDefaults;
        var user = new KeyValueUserData(defaults.StringForKey, (key, value) => defaults.SetString(value, key));
        return new(user, Path.Combine(cache, "cache"), Path.Combine(cache, "content"));
    }
}
