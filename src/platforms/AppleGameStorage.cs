using Foundation;

namespace WindEngine;

internal static class AppleGameStorage
{
    internal static GameStorage Create(IRegistry preferences)
    {
        var files = NSFileManager.DefaultManager;
        string cache = files.GetUrls(NSSearchPathDirectory.CachesDirectory, NSSearchPathDomain.User)[0].Path;
#if TVOS
        return new(new KeyValueUserData(preferences), Path.Combine(cache, "cache"), Path.Combine(cache, "content"));
#else
        string data = files.GetUrls(NSSearchPathDirectory.ApplicationSupportDirectory, NSSearchPathDomain.User)[0].Path;
#if MACOS
        string id = NSBundle.MainBundle.BundleIdentifier ?? throw new InvalidOperationException("A game bundle identifier is required.");
        data = Path.Combine(data, id);
        cache = Path.Combine(cache, id);
#endif
        var storage = GameStorage.FromRoots(data, cache, data);
        Directory.CreateDirectory(storage.ContentDirectory);
        using var url = NSUrl.FromFilename(storage.ContentDirectory);
        using var excluded = NSNumber.FromBoolean(true);
        if (!url.SetResource(NSUrl.IsExcludedFromBackupKey, excluded, out var error))
            throw new IOException("Could not exclude downloaded content from backup: " + error?.LocalizedDescription);
        return storage;
#endif
    }
}
