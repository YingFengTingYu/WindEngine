// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
using System.Buffers.Binary;
using WindEngine.Textures.Decoding.Colors;
using WindEngine.Textures.Decoding.Formats;
using WindEngine.Textures.Decoding.Bitmaps;

namespace WindEngine.Textures.Decoding.Codecs;

internal sealed partial class S3tcTextureCoder
{
    private const int BlockSize = 4;
    private const int TexelsPerBlock = BlockSize * BlockSize;

    private readonly S3tcTransfer _transfer;
    private readonly Dxt5Swizzle _swizzle;

    public S3tcTextureCoder(TextureFormat format)
    {
        if (!TryGetTransfer(format, out _transfer))
        {
            throw CreateUnsupportedFormatException(format);
        }

        Format = format;
        _swizzle = GetDxt5Swizzle(format);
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
            case S3tcTransfer.Dxt1Rgb:
                Decode<TPixel, Dxt1RgbTransfer>(source, destination, rowPitch);
                return;
            case S3tcTransfer.Dxt1RgbSrgb:
                Decode<TPixel, Dxt1RgbSrgbTransfer>(source, destination, rowPitch);
                return;
            case S3tcTransfer.Dxt1Rgba:
                Decode<TPixel, Dxt1RgbaTransfer>(source, destination, rowPitch);
                return;
            case S3tcTransfer.Dxt1RgbaSrgb:
                Decode<TPixel, Dxt1RgbaSrgbTransfer>(source, destination, rowPitch);
                return;
            case S3tcTransfer.Dxt2Rgba:
                Decode<TPixel, Dxt2RgbaTransfer>(source, destination, rowPitch);
                return;
            case S3tcTransfer.Dxt3Rgba:
                Decode<TPixel, Dxt3RgbaTransfer>(source, destination, rowPitch);
                return;
            case S3tcTransfer.Dxt3RgbaSrgb:
                Decode<TPixel, Dxt3RgbaSrgbTransfer>(source, destination, rowPitch);
                return;
            case S3tcTransfer.Dxt3A:
                Decode<TPixel, Dxt3ATransfer>(source, destination, rowPitch);
                return;
            case S3tcTransfer.Dxt3A1111:
                Decode<TPixel, Dxt3A1111Transfer>(source, destination, rowPitch);
                return;
            case S3tcTransfer.Dxt4Rgba:
                Decode<TPixel, Dxt4RgbaTransfer>(source, destination, rowPitch);
                return;
            case S3tcTransfer.Dxt5Rgba:
                Decode<TPixel, Dxt5RgbaTransfer>(source, destination, rowPitch);
                return;
            case S3tcTransfer.Dxt5RgbaSrgb:
                Decode<TPixel, Dxt5RgbaSrgbTransfer>(source, destination, rowPitch);
                return;
            case S3tcTransfer.Dxt5A:
                Decode<TPixel, Dxt5ATransfer>(source, destination, rowPitch);
                return;
            case S3tcTransfer.Dxn:
                Decode<TPixel, DxnTransfer>(source, destination, rowPitch);
                return;
            case S3tcTransfer.Ctx1:
                Decode<TPixel, Ctx1Transfer>(source, destination, rowPitch);
                return;
            default:
                throw CreateUnsupportedFormatException(Format);
        }
    }

    private void Decode<TPixel, TTransfer>(ReadOnlySpan<byte> source, BitmapView<TPixel> destination, int rowPitch)
        where TPixel : unmanaged, IPixel<TPixel>
        where TTransfer : IS3tcTransfer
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
                if (typeof(TTransfer) == typeof(Dxt5RgbaTransfer) && _swizzle != Dxt5Swizzle.None)
                    UnswizzleDxt5(block, _swizzle);
                StoreBlock(block, blockX, blockY, destination);
                blockOffset = checked(blockOffset + TTransfer.BytesPerBlock);
            }

            rowOffset = checked(rowOffset + rowPitch);
        }
    }

    private interface IS3tcTransfer
    {
        static abstract int BytesPerBlock { get; }

        static abstract void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination);
    }

    private readonly struct Dxt1RgbTransfer : IS3tcTransfer
    {
        public static int BytesPerBlock => 8;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination) =>
            DecodeColorBlock(source, Dxt1ColorMode.Rgb, destination);
    }

    private readonly struct Dxt1RgbSrgbTransfer : IS3tcTransfer
    {
        public static int BytesPerBlock => 8;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination)
        {
            DecodeColorBlock(source, Dxt1ColorMode.Rgb, destination);
            DecodeSrgbColors(destination);
        }
    }

    private readonly struct Dxt1RgbaTransfer : IS3tcTransfer
    {
        public static int BytesPerBlock => 8;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination) =>
            DecodeColorBlock(source, Dxt1ColorMode.Rgba, destination);
    }

    private readonly struct Dxt1RgbaSrgbTransfer : IS3tcTransfer
    {
        public static int BytesPerBlock => 8;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination)
        {
            DecodeColorBlock(source, Dxt1ColorMode.Rgba, destination);
            DecodeSrgbColors(destination);
        }
    }

    private readonly struct Dxt2RgbaTransfer : IS3tcTransfer
    {
        public static int BytesPerBlock => 16;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination)
        {
            DecodeColorBlock(source[8..], Dxt1ColorMode.FourColor, destination);
            ExplicitAlphaBlock.Decode(source[..8], destination);
            RecoverPremultipliedAlpha(destination);
        }
    }

    private readonly struct Dxt3RgbaTransfer : IS3tcTransfer
    {
        public static int BytesPerBlock => 16;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination)
        {
            DecodeColorBlock(source[8..], Dxt1ColorMode.FourColor, destination);
            ExplicitAlphaBlock.Decode(source[..8], destination);
        }
    }

    private readonly struct Dxt3RgbaSrgbTransfer : IS3tcTransfer
    {
        public static int BytesPerBlock => 16;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination)
        {
            Dxt3RgbaTransfer.DecodeBlock(source, destination);
            DecodeSrgbColors(destination);
        }
    }

    private readonly struct Dxt3ATransfer : IS3tcTransfer
    {
        public static int BytesPerBlock => 8;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination)
        {
            destination.Clear();
            ExplicitAlphaBlock.Decode(source, destination);
        }
    }

    private readonly struct Dxt3A1111Transfer : IS3tcTransfer
    {
        public static int BytesPerBlock => 8;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination) =>
            DecodeDxt3A1111Block(source, destination);
    }

    private readonly struct Dxt4RgbaTransfer : IS3tcTransfer
    {
        public static int BytesPerBlock => 16;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination)
        {
            DecodeColorBlock(source[8..], Dxt1ColorMode.FourColor, destination);
            DecodeInterpolatedAlphaBlock(source[..8], destination);
            RecoverPremultipliedAlpha(destination);
        }
    }

    private readonly struct Dxt5RgbaTransfer : IS3tcTransfer
    {
        public static int BytesPerBlock => 16;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination)
        {
            DecodeColorBlock(source[8..], Dxt1ColorMode.FourColor, destination);
            DecodeInterpolatedAlphaBlock(source[..8], destination);
        }
    }

    private readonly struct Dxt5RgbaSrgbTransfer : IS3tcTransfer
    {
        public static int BytesPerBlock => 16;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination)
        {
            Dxt5RgbaTransfer.DecodeBlock(source, destination);
            DecodeSrgbColors(destination);
        }
    }

    private readonly struct Dxt5ATransfer : IS3tcTransfer
    {
        public static int BytesPerBlock => 8;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination) =>
            DecodeInterpolatedAlphaOnlyBlock(source, destination);
    }

    private readonly struct DxnTransfer : IS3tcTransfer
    {
        public static int BytesPerBlock => 16;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination)
        {
            InitializeScalarBlock(destination);
            DecodeInterpolatedComponentBlock(source[..8], S3tcScalarComponent.Red, destination);
            DecodeInterpolatedComponentBlock(source[8..], S3tcScalarComponent.Green, destination);
        }
    }

    private readonly struct Ctx1Transfer : IS3tcTransfer
    {
        public static int BytesPerBlock => 8;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination) =>
            DecodeCtx1Block(source, destination);
    }

    private static void DecodeColorBlock(
        ReadOnlySpan<byte> source,
        Dxt1ColorMode colorMode,
        Span<Rgba8UNorm> destination)
    {
        var color0 = BinaryPrimitives.ReadUInt16LittleEndian(source);
        var color1 = BinaryPrimitives.ReadUInt16LittleEndian(source[2..]);
        Span<Rgba8UNorm> palette = stackalloc Rgba8UNorm[4];
        BuildColorPalette(color0, color1, colorMode, palette);

        var indices = BinaryPrimitives.ReadUInt32LittleEndian(source[4..]);
        for (var i = 0; i < TexelsPerBlock; i++)
        {
            destination[i] = palette[(int)((indices >> (i * 2)) & 0x3u)];
        }
    }

    private static void DecodeDxt3A1111Block(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination)
    {
        for (var i = 0; i < TexelsPerBlock; i++)
        {
            var packed = source[i >> 1];
            var bits = (i & 1) == 0 ? packed & 0x0f : packed >> 4;
            destination[i] = new Rgba8UNorm(
                ExpandOneBit((bits >> 3) & 0x1),
                ExpandOneBit((bits >> 2) & 0x1),
                ExpandOneBit((bits >> 1) & 0x1),
                ExpandOneBit(bits & 0x1));
        }
    }

    private static void DecodeInterpolatedAlphaBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination)
    {
        Span<byte> palette = stackalloc byte[8];
        InterpolatedAlphaBlock.BuildPalette(source[0], source[1], rounded: false, palette);

        var indices = ReadAlphaIndices(source);
        for (var i = 0; i < TexelsPerBlock; i++)
        {
            destination[i].Alpha = palette[(int)((indices >> (i * 3)) & 0x7u)];
        }
    }

    private static void DecodeInterpolatedAlphaOnlyBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination)
    {
        InitializeScalarBlock(destination);
        DecodeInterpolatedComponentBlock(source, S3tcScalarComponent.Alpha, destination);
    }

    private static void DecodeInterpolatedComponentBlock(
        ReadOnlySpan<byte> source,
        S3tcScalarComponent component,
        Span<Rgba8UNorm> destination)
    {
        Span<byte> palette = stackalloc byte[8];
        InterpolatedAlphaBlock.BuildPalette(source[0], source[1], rounded: false, palette);

        var indices = ReadAlphaIndices(source);
        for (var i = 0; i < TexelsPerBlock; i++)
        {
            SetComponent(ref destination[i], component, palette[(int)((indices >> (i * 3)) & 0x7u)]);
        }
    }

    private static void DecodeCtx1Block(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination)
    {
        Span<byte> redPalette = stackalloc byte[4];
        Span<byte> greenPalette = stackalloc byte[4];
        BuildCtx1Palette(source[1], source[3], redPalette);
        BuildCtx1Palette(source[0], source[2], greenPalette);

        var indices = BinaryPrimitives.ReadUInt32LittleEndian(source[4..]);
        for (var i = 0; i < TexelsPerBlock; i++)
        {
            var index = (int)((indices >> (i * 2)) & 0x3u);
            destination[i] = new Rgba8UNorm(redPalette[index], greenPalette[index], 0, 255);
        }
    }

    private static void BuildColorPalette(
        ushort color0,
        ushort color1,
        Dxt1ColorMode colorMode,
        Span<Rgba8UNorm> palette)
    {
        var c0 = UnpackRgb565(color0);
        var c1 = UnpackRgb565(color1);
        palette[0] = new Rgba8UNorm(c0.Red, c0.Green, c0.Blue);
        palette[1] = new Rgba8UNorm(c1.Red, c1.Green, c1.Blue);

        if (colorMode == Dxt1ColorMode.FourColor || color0 > color1)
        {
            palette[2] = Interpolate(c0, c1, 2, 1, 3);
            palette[3] = Interpolate(c0, c1, 1, 2, 3);
        }
        else
        {
            palette[2] = Interpolate(c0, c1, 1, 1, 2);
            palette[3] = colorMode == Dxt1ColorMode.Rgb
                ? new Rgba8UNorm(0, 0, 0, 255)
                : new Rgba8UNorm(0, 0, 0, 0);
        }
    }

    private static void BuildCtx1Palette(byte value0, byte value1, Span<byte> palette)
    {
        palette[0] = value0;
        palette[1] = value1;
        palette[2] = (byte)((2 * value0 + value1) / 3);
        palette[3] = (byte)((value0 + 2 * value1) / 3);
    }

    private static Rgba8UNorm Interpolate(Rgb24 a, Rgb24 b, int weightA, int weightB, int divisor)
    {
        var bias = divisor == 3 ? 1 : 0;
        return new Rgba8UNorm(
            (byte)(((weightA * a.Red) + (weightB * b.Red) + bias) / divisor),
            (byte)(((weightA * a.Green) + (weightB * b.Green) + bias) / divisor),
            (byte)(((weightA * a.Blue) + (weightB * b.Blue) + bias) / divisor));
    }

    private static Rgb24 UnpackRgb565(ushort value)
    {
        var red = (value >> 11) & 0x1f;
        var green = (value >> 5) & 0x3f;
        var blue = value & 0x1f;
        return new Rgb24(
            (byte)((red << 3) | (red >> 2)),
            (byte)((green << 2) | (green >> 4)),
            (byte)((blue << 3) | (blue >> 2)));
    }

    private static ulong ReadAlphaIndices(ReadOnlySpan<byte> source)
    {
        ulong indices = 0;
        for (var i = 0; i < 6; i++)
        {
            indices |= (ulong)source[2 + i] << (8 * i);
        }

        return indices;
    }

    private static byte ExpandOneBit(int value) => value == 0 ? byte.MinValue : byte.MaxValue;

    private static void SetComponent(ref Rgba8UNorm pixel, S3tcScalarComponent component, byte value)
    {
        switch (component)
        {
            case S3tcScalarComponent.Red:
                pixel.Red = value;
                return;
            case S3tcScalarComponent.Green:
                pixel.Green = value;
                return;
            case S3tcScalarComponent.Alpha:
                pixel.Alpha = value;
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(component));
        }
    }

    private static void InitializeScalarBlock(Span<Rgba8UNorm> destination)
    {
        for (var i = 0; i < TexelsPerBlock; i++)
        {
            destination[i] = new Rgba8UNorm(0, 0, 0);
        }
    }

    private static void DecodeSrgbColors(Span<Rgba8UNorm> block)
    {
        for (var i = 0; i < TexelsPerBlock; i++)
        {
            block[i].Red = DecodeSrgb(block[i].Red);
            block[i].Green = DecodeSrgb(block[i].Green);
            block[i].Blue = DecodeSrgb(block[i].Blue);
        }
    }

    private static byte DecodeSrgb(byte value) =>
        RgbaColorConversions.Srgb8ToLinearUNorm8(value);

    private static void RecoverPremultipliedAlpha(Span<Rgba8UNorm> block)
    {
        for (int i = 0; i < block.Length; i++) block[i] = RgbaColorConversions.UnpremultiplyAlpha(block[i]);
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
            throw new ArgumentException("Source span is too small for the encoded S3TC texture.", nameof(source));
        }
    }

    private static int GetBlockCount(int size) => (size + BlockSize - 1) / BlockSize;

    private static bool TryGetTransfer(TextureFormat format, out S3tcTransfer transfer)
    {
        if (format == TextureFormats.Bc1Rgb
            || format == TextureFormats.Dxt1Rgb
            || format == TextureFormats.Bc1RgbSrgb
            || format == TextureFormats.Dxt1RgbSrgb)
        {
            transfer = format.ValueKind == TextureValueKind.Srgb ? S3tcTransfer.Dxt1RgbSrgb : S3tcTransfer.Dxt1Rgb;
            return true;
        }
        if (format == TextureFormats.Bc1Rgba
            || format == TextureFormats.Dxt1Rgba
            || format == TextureFormats.Bc1RgbaSrgb
            || format == TextureFormats.Dxt1RgbaSrgb)
        {
            transfer = format.ValueKind == TextureValueKind.Srgb ? S3tcTransfer.Dxt1RgbaSrgb : S3tcTransfer.Dxt1Rgba;
            return true;
        }
        if (format == TextureFormats.Dxt2Rgba)
        {
            transfer = S3tcTransfer.Dxt2Rgba;
            return true;
        }
        if (format == TextureFormats.Bc2Rgba
            || format == TextureFormats.Dxt3Rgba
            || format == TextureFormats.Bc2RgbaSrgb
            || format == TextureFormats.Dxt3RgbaSrgb)
        {
            transfer = format.ValueKind == TextureValueKind.Srgb ? S3tcTransfer.Dxt3RgbaSrgb : S3tcTransfer.Dxt3Rgba;
            return true;
        }
        if (format == TextureFormats.Dxt3A)
        {
            transfer = S3tcTransfer.Dxt3A;
            return true;
        }
        if (format == TextureFormats.Dxt3A1111)
        {
            transfer = S3tcTransfer.Dxt3A1111;
            return true;
        }
        if (format == TextureFormats.Dxt4Rgba)
        {
            transfer = S3tcTransfer.Dxt4Rgba;
            return true;
        }
        if (format == TextureFormats.Bc3Rgba
            || GetDxt5Swizzle(format) != Dxt5Swizzle.None
            || format == TextureFormats.Dxt5Rgba
            || format == TextureFormats.Bc3RgbaSrgb
            || format == TextureFormats.Dxt5RgbaSrgb)
        {
            transfer = format.ValueKind == TextureValueKind.Srgb ? S3tcTransfer.Dxt5RgbaSrgb : S3tcTransfer.Dxt5Rgba;
            return true;
        }
        if (format == TextureFormats.Dxt5A)
        {
            transfer = S3tcTransfer.Dxt5A;
            return true;
        }
        if (format == TextureFormats.Dxn)
        {
            transfer = S3tcTransfer.Dxn;
            return true;
        }
        if (format == TextureFormats.Ctx1)
        {
            transfer = S3tcTransfer.Ctx1;
            return true;
        }
        transfer = default;
        return false;
    }

    private static NotSupportedException CreateUnsupportedFormatException(TextureFormat format) =>
        new($"S3TC texture coder does not support texture format '{format.Name}'.");

    private readonly record struct Rgb24(byte Red, byte Green, byte Blue);

    private enum S3tcScalarComponent
    {
        Red,
        Green,
        Alpha
    }

    private enum S3tcTransfer
    {
        Dxt1Rgb,
        Dxt1RgbSrgb,
        Dxt1Rgba,
        Dxt1RgbaSrgb,
        Dxt2Rgba,
        Dxt3Rgba,
        Dxt3RgbaSrgb,
        Dxt3A,
        Dxt3A1111,
        Dxt4Rgba,
        Dxt5Rgba,
        Dxt5RgbaSrgb,
        Dxt5A,
        Dxn,
        Ctx1,
    }

    private enum Dxt1ColorMode
    {
        Rgb,
        Rgba,
        FourColor
    }
}
