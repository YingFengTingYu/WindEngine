using WindEngine.App.Storage;
using Foundation;

namespace WindEngine.Platforms.tvOS.Platform;

internal static class AppleGameStorage
{
    internal static GameStorage Create(IRegistry preferences)
    {
        var files = NSFileManager.DefaultManager;
        string cache = files.GetUrls(NSSearchPathDirectory.CachesDirectory, NSSearchPathDomain.User)[0].Path;
        return new(new KeyValueUserData(preferences), Path.Combine(cache, "cache"), Path.Combine(cache, "content"));
    }
}
