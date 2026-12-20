using WindEngine.Textures.Basis;
using WindEngine.Textures.Layout;

namespace WindEngine.Textures.Upload;

internal static class TextureUploadPlanner
{
    // Capability queries stay on the graphics owner. The resulting plan can run on a worker.
    internal static TexturePlan PlanForDevice(IAssetTextureDriver driver, AssetTextureInfo texture, int length)
    {
        var mips = texture.Mips.ToArray();
        string source = texture.Encoding;
        bool basis = BasisCapabilities.IsBasis(source);
        TextureLayout.ValidateStorage(texture, length);

        if (driver != null && (mips[0].Width > driver.MaxAssetTextureWidth || mips[0].Height > driver.MaxAssetTextureHeight))
            throw new NotSupportedException($"Texture {mips[0].Width}x{mips[0].Height} exceeds the device limit {driver.MaxAssetTextureWidth}x{driver.MaxAssetTextureHeight}. Build assets with a matching maxTextureSize.");
        if (mips.Length > 1 && driver is IAssetTextureMipLimit limited)
        {
            int count = limited.GetMipLimit(source, mips);
            if (count > 0 && count < mips.Length)
            {
                var prefix = new AssetMip[count];
                Array.Copy(mips, prefix, count);
                if (driver.SupportsAssetTexture(source, prefix))
                {
                    // Keep the original blob and offsets, even when smaller levels precede larger ones.
                    int bytes = 0;
                    foreach (var level in prefix) bytes = checked(bytes + level.Length);
                    return new(texture, null, source, mips, length, source, prefix, bytes, null, true);
                }
            }
        }
        string upload = SelectLayout(driver, texture);
        if (upload == null && mips.Length > 1)
        {
            mips = [mips[0]];
            upload = SelectLayout(driver, texture with { Mips = mips });
        }
        bool native = upload != null;
        upload ??= "rgba8888"; // The generic image API accepts a single RGBA8 level.
        bool raw = TextureLayout.IsSourcePixelLayout(source);
        string cached = null;
        if (!raw && source != upload) cached = basis && !TextureLayout.IsPixelLayout(upload) ? upload : "rgba8888";
        string storage = cached ?? source;
        var storedLevels = cached == null ? mips : TextureLayout.PackedLevels(storage, mips, out length);

        var uploadedLevels = storedLevels;
        int uploadLength = length;
        bool expand = storage is "rgba4444" or "rgb565" or "rgba5551" && upload is "rgba8888" or "bgra8888";
        int[] order = null;
        if (expand)
        {
            for (int i = 1; i < storedLevels.Length; i++)
                if (storedLevels[i].Offset < storedLevels[i - 1].Offset)
                {
                    order = TextureLayout.PhysicalOrder(storedLevels);
                    break;
                }
            uploadedLevels = TextureLayout.PackedLevels(upload, storedLevels, out uploadLength, order);
        }
        return new(texture, cached, storage, storedLevels, length, upload, uploadedLevels, uploadLength, order, native);
    }

    private static string SelectLayout(IAssetTextureDriver driver, AssetTextureInfo info)
    {
        if (driver == null) return null;
        string source = info.Encoding;
        var mips = info.Mips;
        if (source is "etc1s" or "uastc")
        {
            foreach (var target in BclCompat.ReadOnlyItems(BasisCapabilities.ColorCandidates(info)))
            {
                string name = BasisCapabilities.Name(target);
                if (BasisCapabilities.Supports(info, target) && SupportsLayout(driver, info, name)) return name;
            }
        }
        else if (driver.SupportsAssetTexture(source, mips)) return source;

        if (source == "rgb565" && SupportsLayout(driver, info, "bgr565")) return "bgr565";
        if (source == "rgba5551" && SupportsLayout(driver, info, "argb1555")) return "argb1555";
        if (source == "rgba4444")
        {
            if (SupportsLayout(driver, info, "argb4444")) return "argb4444";
            if (SupportsLayout(driver, info, "bgra4444")) return "bgra4444";
        }
        if (source != "rgba8888" && SupportsLayout(driver, info, "rgba8888")) return "rgba8888";
        if (SupportsLayout(driver, info, "bgra8888")) return "bgra8888";
        return null;
    }

    private static bool SupportsLayout(IAssetTextureDriver driver, AssetTextureInfo info, string target)
    {
        var source = info.Mips;
        bool raw = TextureLayout.IsSourcePixelLayout(info.Encoding);
        if (raw && TextureLayout.Pitch(info.Encoding, 1) == TextureLayout.Pitch(target, 1))
            return driver.SupportsAssetTexture(target, source);
        int[] order = null;
        if (raw)
            for (int i = 1; i < source.Count; i++)
                if (source[i].Offset < source[i-1].Offset) { order = TextureLayout.PhysicalOrder(source); break; }
        return driver.SupportsAssetTexture(target, TextureLayout.PackedLevels(target, source, out _, order));
    }
}
