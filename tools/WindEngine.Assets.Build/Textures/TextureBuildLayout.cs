using System.Numerics;
using TextureCompressor.Formats;
using WindEngine.Textures.Formats;

namespace WindEngine.Build.Textures;

internal readonly record struct TextureBuildLayout(string Encoding, TextureFormat Format, int Width, int Height)
{
    internal static TextureBuildLayout Create(string id, int width, int height, string encoding, int limit, bool atlasPage)
    {
        if (width < 1 || width > limit || height < 1 || height > limit) throw new InvalidDataException($"Texture {id} ({width}x{height}) exceeds the {limit} pixel profile. Resize the sprite or import scenery as wind.tiled-image.");
        encoding = TextureFormatInfo.CanonicalName(encoding);
        var format = Codecs.TextureEncoders.GetFormat(encoding);
        int PhysicalSize(int size, int blockSize)
        {
            if (TextureFormatInfo.IsPvrtc1(encoding)) return (int)BitOperations.RoundUpToPowerOf2((uint)size);
            // ASTC permits partial edge blocks. Its footprint need not divide the atlas extent.
            if (atlasPage && TextureFormatInfo.TryAstc(encoding, out _, out _)) return (int)BitOperations.RoundUpToPowerOf2((uint)size);
            int aligned = (size + blockSize - 1) / blockSize * blockSize;
            return atlasPage ? (int)BitOperations.RoundUpToPowerOf2((uint)aligned) : aligned;
        }
        int paddedWidth = PhysicalSize(width, format.BlockWidth);
        int paddedHeight = PhysicalSize(height, format.BlockHeight);
        if (TextureFormatInfo.TryAstc(encoding, out _, out bool hdr) && (paddedWidth > limit || paddedHeight > limit))
            return Create(id, width, height, hdr ? "astc4x4-hdr" : "astc4x4", limit, atlasPage);
        if (paddedWidth > limit || paddedHeight > limit)
            throw new InvalidDataException($"Padded texture {id} exceeds the {limit} pixel profile.");
        return new(encoding, format, paddedWidth, paddedHeight);
    }
}
