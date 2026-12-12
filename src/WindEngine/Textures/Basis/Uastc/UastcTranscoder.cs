using WindEngine.Textures.Formats;

namespace WindEngine.Textures.Basis.Uastc;

internal static class UastcTranscoder
{
    internal static void Transcode(BasisTarget target, BasisSource source, AssetMip[] levels, Span<byte> output)
    {
        const int inputSize = 16;
        using var reader = new UastcMipReader(source.Bytes);
        int stride = TextureFormatInfo.Get(BasisCapabilities.Name(target)).BytesPerBlock;
        Span<byte> block = stackalloc byte[inputSize];
        for (int i = 0; i < levels.Length; i++)
        {
            var level = levels[i];
            var dest = output.Slice((int)level.Offset, level.Length);
            var input = reader.Read(source.Bytes, source.Texture.Mips[i], stride == inputSize ? dest : default);
            if (target == BasisTarget.Rgba32)
            {
                UastcBlock.DecodeRgba(input, level.Width, level.Height, dest);
                continue;
            }
            int count = input.Length / inputSize;
            if (dest.Length != checked(count * stride)) throw new InvalidDataException("Invalid UASTC target mip size.");
            bool inPlace = input.Overlaps(dest);
            for (int b = 0; b < count; b++)
            {
                var src = input.Slice(b * inputSize, inputSize);
                var dst = dest.Slice(b * stride, stride);
                if (inPlace) src.CopyTo(block);
                UastcBlock.Transcode(inPlace ? block : src, dst, target);
            }
        }
    }
}
