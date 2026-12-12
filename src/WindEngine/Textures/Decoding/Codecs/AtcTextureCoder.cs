// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
using System.Numerics;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using WindEngine.Textures.Decoding.Colors;
using WindEngine.Textures.Decoding.Formats;
using WindEngine.Textures.Decoding.Bitmaps;

namespace WindEngine.Textures.Decoding.Codecs;

internal sealed class AtcTextureCoder
{
    private const int BlockSize = 4;
    private const int TexelsPerBlock = BlockSize * BlockSize;

    private readonly AtcTransfer _transfer;

    public AtcTextureCoder(TextureFormat format)
    {
        if (!TryGetTransfer(format, out _transfer))
        {
            throw CreateUnsupportedFormatException(format);
        }

        Format = format;
    }

    public TextureFormat Format { get; }

    public int GetDefaultPitch(int width) => Format.GetRowByteCount(width);

    public int GetEncodedByteCount(int width, int height, int rowPitch)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);

        var rowByteCount = GetDefaultPitch(width);
        if (rowPitch < rowByteCount)
        {
            throw new ArgumentOutOfRangeException(nameof(rowPitch), "Row pitch must be at least the packed block-row byte count.");
        }

        return checked(rowPitch * GetBlockCount(height));
    }

    public void Decode<TPixel>(ReadOnlySpan<byte> source, BitmapView<TPixel> destination, int rowPitch)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        ValidateSourceLength(destination.Width, destination.Height, source, rowPitch);
        DecodeByTransfer(source, destination, rowPitch);
    }

    private void DecodeByTransfer<TPixel>(ReadOnlySpan<byte> source, BitmapView<TPixel> destination, int rowPitch)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        switch (_transfer)
        {
            case AtcTransfer.Rgb:
                Decode<TPixel, AtcRgbTransfer>(source, destination, rowPitch);
                return;
            case AtcTransfer.RgbaExplicitAlpha:
                Decode<TPixel, AtcRgbaExplicitAlphaTransfer>(source, destination, rowPitch);
                return;
            case AtcTransfer.RgbaInterpolatedAlpha:
                Decode<TPixel, AtcRgbaInterpolatedAlphaTransfer>(source, destination, rowPitch);
                return;
            default:
                throw CreateUnsupportedFormatException(Format);
        }
    }

    private static void Decode<TPixel, TTransfer>(ReadOnlySpan<byte> source, BitmapView<TPixel> destination, int rowPitch)
        where TPixel : unmanaged, IPixel<TPixel>
        where TTransfer : IAtcTransfer
    {
        var blockCountX = GetBlockCount(destination.Width);
        var blockCountY = GetBlockCount(destination.Height);
        Span<Rgba8UNorm> block = stackalloc Rgba8UNorm[TexelsPerBlock];

        var rowOffset = 0;
        for (var blockY = 0; blockY < blockCountY; blockY++)
        {
            var blockOffset = rowOffset;
            for (var blockX = 0; blockX < blockCountX; blockX++)
            {
                TTransfer.DecodeBlock(source.Slice(blockOffset, TTransfer.BytesPerBlock), block);
                StoreBlock(block, blockX, blockY, destination);
                blockOffset = checked(blockOffset + TTransfer.BytesPerBlock);
            }

            rowOffset = checked(rowOffset + rowPitch);
        }
    }

    private interface IAtcTransfer
    {
        static abstract int BytesPerBlock { get; }

        static abstract void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination);
    }

    private readonly struct AtcRgbTransfer : IAtcTransfer
    {
        public static int BytesPerBlock => 8;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination) =>
            DecodeColorBlock(source, destination);
    }

    private readonly struct AtcRgbaExplicitAlphaTransfer : IAtcTransfer
    {
        public static int BytesPerBlock => 16;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination)
        {
            DecodeColorBlock(source[8..], destination);
            ExplicitAlphaBlock.Decode(source[..8], destination);
        }
    }

    private readonly struct AtcRgbaInterpolatedAlphaTransfer : IAtcTransfer
    {
        public static int BytesPerBlock => 16;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination)
        {
            DecodeColorBlock(source[8..], destination);
            DecodeInterpolatedAlphaBlock(source[..8], destination);
        }
    }

    private static void DecodeColorBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination)
    {
        var color0 = BinaryPrimitives.ReadUInt16LittleEndian(source);
        var color1 = BinaryPrimitives.ReadUInt16LittleEndian(source[2..]);
        var palette = new InlineArray4<Rgba8UNorm>();
        BuildColorPalette(color0, color1, palette);

        var indices = BinaryPrimitives.ReadUInt32LittleEndian(source[4..]);
        for (var i = 0; i < TexelsPerBlock; i++)
        {
            destination[i] = palette[(int)((indices >> (i * 2)) & 0x3u)];
        }
    }

    private static void DecodeInterpolatedAlphaBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination)
    {
        var palette = new InlineArray8<byte>();
        InterpolatedAlphaBlock.BuildPalette(source[0], source[1], rounded: true, palette);

        var indices = ReadAlphaIndices(source);
        for (var i = 0; i < TexelsPerBlock; i++)
        {
            destination[i].Alpha = palette[(int)((indices >> (i * 3)) & 0x7u)];
        }
    }

    private static void BuildColorPalette(ushort color0, ushort color1, Span<Rgba8UNorm> palette)
    {
        var c1 = UnpackRgb565(color1);
        if ((color0 & 0x8000) == 0)
        {
            var c0 = UnpackRgb555(color0);
            palette[0] = new Rgba8UNorm(c0.Red, c0.Green, c0.Blue);
            palette[1] = Interpolate(c0, c1, 5, 3, 8);
            palette[2] = Interpolate(c0, c1, 3, 5, 8);
            palette[3] = new Rgba8UNorm(c1.Red, c1.Green, c1.Blue);
            return;
        }

        var c2 = UnpackRgb555((ushort)(color0 & 0x7fff));
        palette[0] = new Rgba8UNorm(0, 0, 0);
        palette[1] = SubtractQuarter(c2, c1);
        palette[2] = new Rgba8UNorm(c2.Red, c2.Green, c2.Blue);
        palette[3] = new Rgba8UNorm(c1.Red, c1.Green, c1.Blue);
    }

    private static Rgba8UNorm Interpolate(Rgb24 a, Rgb24 b, int weightA, int weightB, int divisor) =>
        new(
            (byte)(((weightA * a.Red) + (weightB * b.Red)) / divisor),
            (byte)(((weightA * a.Green) + (weightB * b.Green)) / divisor),
            (byte)(((weightA * a.Blue) + (weightB * b.Blue)) / divisor));

    private static Rgba8UNorm SubtractQuarter(Rgb24 value, Rgb24 subtrahend) =>
        new(
            SubtractQuarter(value.Red, subtrahend.Red),
            SubtractQuarter(value.Green, subtrahend.Green),
            SubtractQuarter(value.Blue, subtrahend.Blue));

    private static byte SubtractQuarter(byte value, byte subtrahend) =>
        (byte)Math.Max(0, value - (subtrahend / 4));

    private static Rgb24 UnpackRgb555(ushort value)
    {
        var red = (value >> 10) & 0x1f;
        var green = (value >> 5) & 0x1f;
        var blue = value & 0x1f;
        return new Rgb24(Expand5(red), Expand5(green), Expand5(blue));
    }

    private static Rgb24 UnpackRgb565(ushort value)
    {
        var red = (value >> 11) & 0x1f;
        var green = (value >> 5) & 0x3f;
        var blue = value & 0x1f;
        return new Rgb24(Expand5(red), Expand6(green), Expand5(blue));
    }

    private static byte Expand5(int value) => (byte)((value << 3) | (value >> 2));

    private static byte Expand6(int value) => (byte)((value << 2) | (value >> 4));

    private static ulong ReadAlphaIndices(ReadOnlySpan<byte> source)
    {
        ulong indices = 0;
        for (var i = 0; i < 6; i++)
        {
            indices |= (ulong)source[2 + i] << (8 * i);
        }

        return indices;
    }

    private static void StoreBlock<TPixel>(
        ReadOnlySpan<Rgba8UNorm> block,
        int blockX,
        int blockY,
        BitmapView<TPixel> destination)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        var originX = blockX * BlockSize;
        var originY = blockY * BlockSize;
        var blockOffset = 0;
        for (var y = 0; y < BlockSize; y++)
        {
            var destinationY = originY + y;
            if (destinationY >= destination.Height)
            {
                break;
            }

            var destinationRow = destination.GetRowSpan(destinationY);
            var destinationX = originX;
            var rowBlockOffset = blockOffset;
            for (var x = 0; x < BlockSize; x++)
            {
                if (destinationX >= destination.Width)
                {
                    break;
                }

                destinationRow[destinationX] = TPixel.FromRgba8UNorm(block[rowBlockOffset++]);
                destinationX++;
            }

            blockOffset += BlockSize;
        }
    }

    private void ValidateSourceLength(int width, int height, ReadOnlySpan<byte> source, int rowPitch)
    {
        var requiredBytes = GetEncodedByteCount(width, height, rowPitch);
        if (source.Length < requiredBytes)
        {
            throw new ArgumentException("Source span is too small for the encoded ATC texture.", nameof(source));
        }
    }

    private static int GetBlockCount(int size) => (size + BlockSize - 1) / BlockSize;

    private static bool TryGetTransfer(TextureFormat format, out AtcTransfer transfer)
    {
        if (format == TextureFormats.AtcRgb)
        {
            transfer = AtcTransfer.Rgb;
            return true;
        }

        if (format == TextureFormats.AtcRgbaExplicitAlpha)
        {
            transfer = AtcTransfer.RgbaExplicitAlpha;
            return true;
        }

        if (format == TextureFormats.AtcRgbaInterpolatedAlpha)
        {
            transfer = AtcTransfer.RgbaInterpolatedAlpha;
            return true;
        }

        transfer = default;
        return false;
    }

    private static NotSupportedException CreateUnsupportedFormatException(TextureFormat format) =>
        new($"ATC texture coder does not support texture format '{format.Name}'.");

    private readonly record struct Rgb24(byte Red, byte Green, byte Blue);

    private enum AtcTransfer
    {
        Rgb,
        RgbaExplicitAlpha,
        RgbaInterpolatedAlpha
    }

}
