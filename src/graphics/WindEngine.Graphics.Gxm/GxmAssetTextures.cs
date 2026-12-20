using System.Numerics;
using WindEngine.Graphics.Imaging;
using WindEngine.Textures;
using WindEngine.Textures.Formats;
using static Vita.SceGxmTextureFormat;

namespace WindEngine.Graphics.Gxm;

/// <summary>Live device asset textures. Storage includes row and mip padding.
/// CDRAM and main memory report actual page-aligned kernel allocations.</summary>
public readonly record struct GxmAssetTextureMemory(int Count, long StorageBytes, long CdramBytes, long MainBytes);

public sealed unsafe partial class GxmGraphicsDriver : IAssetTextureDriver
{
    /// <summary>Query on the render thread, optionally filtering by the uploaded encoding.
    /// Excludes scanout, render targets, writable images and CPU-side caches.</summary>
    public GxmAssetTextureMemory GetAssetTextureMemory(string? encoding = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (encoding != null) encoding = TextureFormatInfo.CanonicalName(encoding);
        int count = 0;
        long storage = 0, cdram = 0, main = 0;
        foreach (var image in images)
        {
            var texture = image.Resource;
            if (texture.Asset is not { } asset || (encoding != null && encoding != asset.Encoding))
                continue;
            count++;
            storage += asset.Size;
            if (texture.Data.InCdram) cdram += texture.Data.Length;
            else main += texture.Data.Length;
        }
        return new(count, storage, cdram, main);
    }

    bool IAssetTextureDriver.ConsumesUploadBeforeReturn => true;
    bool IAssetTextureDriver.NeedsAssetPixelSource(string encoding) => encoding != "rgba8888";

    public bool SupportsAssetTexture(string encoding, IReadOnlyList<AssetMip> mips) =>
        GxmUpload.TryPlan(encoding, mips, int.MaxValue, out _);

    public DeviceImage CreateAssetTexture(string encoding, IReadOnlyList<AssetMip> mips, ReadOnlyMemory<byte> data)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!GxmUpload.TryPlan(encoding, mips, data.Length, out var upload))
            throw new ArgumentException($"Unsupported or invalid GXM texture layout: {encoding}", nameof(mips));

        var image = new Surface(this, mips[0].Width, mips[0].Height, false, upload);
        try
        {
            upload.Copy(mips, data.Span, new Span<byte>(image.Resource.Data.Address, upload.Size));
            return image.AccountMipChain(mips);
        }
        catch { image.Dispose(); throw; }
    }
}

internal readonly record struct GxmUpload(string Encoding, SceGxmTextureFormat Format,
    TextureFormatInfo Layout, int Size, int Levels)
{
    internal bool Swizzled => Levels > 1 || Layout.Twiddled || Layout.Encoding == BlockEncoding.Pvrtc2;

    private static SceGxmTextureFormat? NativeFormat(string encoding) => encoding switch
    {
        "rgba8888" => SCE_GXM_TEXTURE_FORMAT_U8U8U8U8_ABGR,
        "bgra8888" => SCE_GXM_TEXTURE_FORMAT_U8U8U8U8_ARGB,
        "rgba4444" => SCE_GXM_TEXTURE_FORMAT_U4U4U4U4_RGBA,
        "rgba5551" => SCE_GXM_TEXTURE_FORMAT_U5U5U5U1_RGBA,
        "rgb565" => SCE_GXM_TEXTURE_FORMAT_U5U6U5_RGB,
        "argb1555" => SCE_GXM_TEXTURE_FORMAT_U1U5U5U5_ARGB,
        "argb4444" => SCE_GXM_TEXTURE_FORMAT_U4U4U4U4_ARGB,
        "bgra4444" => SCE_GXM_TEXTURE_FORMAT_U4U4U4U4_BGRA,
        "bgr565" => SCE_GXM_TEXTURE_FORMAT_U5U6U5_BGR,
        "bc1" => SCE_GXM_TEXTURE_FORMAT_UBC1_ABGR,
        "bc2" => SCE_GXM_TEXTURE_FORMAT_UBC2_ABGR,
        "bc3" => SCE_GXM_TEXTURE_FORMAT_UBC3_ABGR,
        "bc4" => SCE_GXM_TEXTURE_FORMAT_UBC4_R,
        "bc5" => SCE_GXM_TEXTURE_FORMAT_UBC5_GR,
        "etc1" => SCE_GXM_TEXTURE_FORMAT_ETC1_1BGR,
        "pvrtc1-2-rgb" => SCE_GXM_TEXTURE_FORMAT_PVRT2BPP_1BGR,
        "pvrtc1-2-rgba" => SCE_GXM_TEXTURE_FORMAT_PVRT2BPP_ABGR,
        "pvrtc1-4-rgb" => SCE_GXM_TEXTURE_FORMAT_PVRT4BPP_1BGR,
        "pvrtc1-4" => SCE_GXM_TEXTURE_FORMAT_PVRT4BPP_ABGR,
        "pvrtc2-2" => SCE_GXM_TEXTURE_FORMAT_PVRTII2BPP_ABGR,
        "pvrtc2-4" => SCE_GXM_TEXTURE_FORMAT_PVRTII4BPP_ABGR,
        _ => null
    };

    private static int Pitch(TextureFormatInfo format, int width) =>
        format.Columns((width + 7) & ~7) * format.BytesPerBlock;

    internal static bool TryPlan(string name, IReadOnlyList<AssetMip> mips, int length, out GxmUpload upload)
    {
        upload = default;
        string encoding = TextureFormatInfo.CanonicalName(name);
        if (mips == null || mips.Count is < 1 or > 13 || NativeFormat(encoding) is not { } native)
            return false;

        var format = TextureFormatInfo.Get(encoding);
        bool pvrtc = format.Twiddled || format.Encoding == BlockEncoding.Pvrtc2;
        int size = 0;
        for (int i = 0; i < mips.Count; i++)
        {
            var m = mips[i];
            if (m == null || m.Width is < 1 or > 4096 || m.Height is < 1 or > 4096 ||
                m.Offset < 0 || m.Length <= 0 || m.Offset > length - m.Length) return false;
            // The native mip chain stops when either axis reaches one.
            if (i > 0 && (m.Width != mips[i - 1].Width / 2 || m.Height != mips[i - 1].Height / 2))
                return false;
            if ((mips.Count > 1 || pvrtc) && (!BitOperations.IsPow2(m.Width) || !BitOperations.IsPow2(m.Height)))
                return false;
            if (pvrtc && (m.Width < 2 * format.BlockWidth || m.Height < 2 * format.BlockHeight))
                return false;
            if (format.Measure(m.Width, m.Height) != (m.RowPitch, m.Length)) return false;
            for (int j = 0; j < i; j++)
                if (m.Offset < mips[j].Offset + mips[j].Length && mips[j].Offset < m.Offset + m.Length)
                    return false;
            size += pvrtc || mips.Count > 1 ? m.Length : Pitch(format, m.Width) * format.Rows(m.Height);
        }
        upload = new(encoding, native, format, size, mips.Count);
        return true;
    }

    internal void Copy(IReadOnlyList<AssetMip> mips, ReadOnlySpan<byte> data, Span<byte> dest)
    {
        for (int i = 0; i < Levels; i++)
        {
            var m = mips[i];
            var source = data.Slice((int)m.Offset, m.Length);
            if (Swizzled && !Layout.Twiddled)
            {
                // PVRTC1 is already twiddled. For PVRTC2 and mip chains, interleave
                // words, compressed blocks or individual texels, never their bytes.
                int w = Layout.Columns(m.Width), h = Layout.Rows(m.Height), bytes = Layout.BytesPerBlock;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        source.Slice((y * w + x) * bytes, bytes).CopyTo(dest.Slice(Index(w, h, x, y) * bytes, bytes));
                dest = dest[m.Length..];
                continue;
            }

            int pitch = Pitch(Layout, m.Width);
            if (Layout.Twiddled || m.RowPitch == pitch)
            {
                source.CopyTo(dest);
                dest = dest[m.Length..];
                continue;
            }
            for (int row = 0; row < Layout.Rows(m.Height); row++)
            {
                source.Slice(row * m.RowPitch, m.RowPitch).CopyTo(dest);
                dest[m.RowPitch..pitch].Clear();
                dest = dest[pitch..];
            }
        }
    }

    // Interleave the low bits, preserving the remaining bits of the long axis.
    internal static int Index(int w, int h, int x, int y)
    {
        static int Spread(int v)
        {
            v = (v | v << 8) & 0x00ff00ff;
            v = (v | v << 4) & 0x0f0f0f0f;
            v = (v | v << 2) & 0x33333333;
            return (v | v << 1) & 0x55555555;
        }

        int side = Math.Min(w, h);
        return ((x | y) & -side) * side | Spread(x & (side - 1)) << 1 | Spread(y & (side - 1));
    }
}
