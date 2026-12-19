using WindEngine.Graphics.Imaging;
using WindEngine.Textures;
using WindEngine.Textures.Formats;
using WindEngine.Textures.Layout;

namespace WindEngine.Graphics.Gnm;

public sealed partial class GnmGraphicsDriver : IAssetTextureDriver
{
    bool IAssetTextureDriver.ConsumesUploadBeforeReturn => true;

    private static bool TryLayout(string encoding, IReadOnlyList<AssetMip> mips, int length, out GnmFormat format)
    {
        format = GnmFormat.Invalid;
        if (mips is not { Count: >= 1 and <= TextureLayout.MaxLevels })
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
        if (format == GnmFormat.Invalid) return false;
        var levels = mips as AssetMip[] ?? mips.ToArray();
        if (Array.IndexOf(levels, null) >= 0) return false;
        try
        {
            TextureLayout.ValidateStorage(new(encoding, "premultiplied", "linear", levels), length);
            return true;
        }
        catch (InvalidDataException) { return false; }
    }

    public bool SupportsAssetTexture(string encoding, IReadOnlyList<AssetMip> mips) =>
        TryLayout(encoding, mips, int.MaxValue, out _);

    public DeviceImage CreateAssetTexture(string encoding, IReadOnlyList<AssetMip> mips, ReadOnlyMemory<byte> data)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!TryLayout(encoding, mips, data.Length, out var format))
            throw new ArgumentException($"Unsupported or invalid GNM texture layout: {encoding}", nameof(mips));

        var mip = mips[0];
        if (format != GnmFormat.Rgba8 || mips.Count > 1)
        {
            Span<int> offsets = stackalloc int[mips.Count];
            for (int i = 0; i < offsets.Length; ++i) offsets[i] = checked((int)mips[i].Offset);
            return new Surface(this, mip.Width, mip.Height, false, format, data.Span, offsets);
        }

        var bytes = data.Span.Slice((int)mip.Offset, mip.Length);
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
