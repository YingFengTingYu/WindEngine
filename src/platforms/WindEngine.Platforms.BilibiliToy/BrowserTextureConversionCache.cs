using WindEngine.Textures;
using WindEngine.Textures.Cache;

namespace WindEngine.Platforms.BilibiliToy;

// The browser bridge verifies restored files before exposing them and manages persistent storage quota.
internal sealed class BrowserTextureConversionCache(string cacheRoot)
    : TextureConversionCache(DirectoryFor(cacheRoot), verifyReads: false, trimFiles: false)
{
    protected override string FormatKey(string key, string bundleHash) =>
        bundleHash == null ? key : bundleHash + "-" + key;
}
