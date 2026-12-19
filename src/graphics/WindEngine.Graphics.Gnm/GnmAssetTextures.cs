using WindEngine.Graphics.Imaging;
using WindEngine.Textures;
using WindEngine.Textures.Formats;

namespace WindEngine.Graphics.Gnm;

public sealed partial class GnmGraphicsDriver : IAssetTextureDriver, IAssetTextureMipLimit
{
    bool IAssetTextureDriver.ConsumesUploadBeforeReturn => true;

    // Sprite shaders explicitly sample LOD zero. Let the planner keep the base
    // level in its original encoding, including when it follows smaller mips.
    int IAssetTextureMipLimit.GetMipLimit(string encoding, IReadOnlyList<AssetMip> mips) => 1;

    private static bool TryLayout(string encoding, IReadOnlyList<AssetMip> mips, int length, out GnmFormat format)
    {
        format = GnmFormat.Invalid;
        if (mips is not { Count: 1 } || mips[0] is not { } mip ||
            mip.Width is < 1 or > 4096 || mip.Height is < 1 or > 4096 ||
            mip.Length <= 0 || mip.Offset < 0 || mip.Offset > length - mip.Length)
            return false;

        encoding = TextureFormatInfo.CanonicalName(encoding);
        format = encoding switch
        {
            "rgba8888" => GnmFormat.Rgba8,
            "bc1" => GnmFormat.Bc1,
            "bc2" => GnmFormat.Bc2,
            "bc3" => GnmFormat.Bc3,
            "bc4" => GnmFormat.Bc4,
            "bc5" => GnmFormat.Bc5,
            "bc6h-ufloat" => GnmFormat.Bc6HUFloat,
            "bc6h-sfloat" => GnmFormat.Bc6HSFloat,
            "bc7" => GnmFormat.Bc7,
            _ => GnmFormat.Invalid
        };
        return format != GnmFormat.Invalid &&
            TextureFormatInfo.Get(encoding).Measure(mip.Width, mip.Height) == (mip.RowPitch, mip.Length);
    }

    public bool SupportsAssetTexture(string encoding, IReadOnlyList<AssetMip> mips) =>
        TryLayout(encoding, mips, int.MaxValue, out _);

    public DeviceImage CreateAssetTexture(string encoding, IReadOnlyList<AssetMip> mips, ReadOnlyMemory<byte> data)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!TryLayout(encoding, mips, data.Length, out var format))
            throw new ArgumentException($"Unsupported or invalid GNM texture layout: {encoding}", nameof(mips));

        var mip = mips[0];
        var bytes = data.Span.Slice((int)mip.Offset, mip.Length);
        if (format != GnmFormat.Rgba8)
            return new Surface(this, mip.Width, mip.Height, false, format, bytes);

        var image = new Surface(this, mip.Width, mip.Height, false);
        try
        {
            var dest = Pixels(image, out int pitch);
            for (int row = 0; row < mip.Height; ++row)
                bytes.Slice(row * mip.RowPitch, mip.RowPitch).CopyTo(dest.Slice(row * pitch * 4, mip.RowPitch));
            return image;
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }
}
