// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
#nullable enable
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using WindEngine.Textures.Decoding.Colors;
using WindEngine.Textures.Decoding.Formats;
using WindEngine.Textures.Decoding.Bitmaps;

namespace WindEngine.Textures.Decoding.Codecs;

internal sealed class EtcTextureCoder
{
    private const int BlockSize = 4;
    private const int TexelsPerBlock = BlockSize * BlockSize;

    private static readonly int[] SEtcModifierTable =
    [
        -8, -2, 2, 8,
        -17, -5, 5, 17,
        -29, -9, 9, 29,
        -42, -13, 13, 42,
        -60, -18, 18, 60,
        -80, -24, 24, 80,
        -106, -33, 33, 106,
        -183, -47, 47, 183
    ];

    private static readonly int[] SEtcUnscramble = [2, 3, 1, 0];
    private static readonly int[] SEtcDistanceTable = [3, 6, 11, 16, 23, 32, 41, 64];

    private static readonly int[] SEacModifierTable =
    [
        -3, -6, -9, -15, 2, 5, 8, 14,
        -3, -7, -10, -13, 2, 6, 9, 12,
        -2, -5, -8, -13, 1, 4, 7, 12,
        -2, -4, -6, -13, 1, 3, 5, 12,
        -3, -6, -8, -12, 2, 5, 7, 11,
        -3, -7, -9, -11, 2, 6, 8, 10,
        -4, -7, -8, -11, 3, 6, 7, 10,
        -3, -5, -8, -11, 2, 4, 7, 10,
        -2, -6, -8, -10, 1, 5, 7, 9,
        -2, -5, -8, -10, 1, 4, 7, 9,
        -2, -4, -8, -10, 1, 3, 7, 9,
        -2, -5, -7, -10, 1, 4, 6, 9,
        -3, -4, -7, -10, 2, 3, 6, 9,
        -1, -2, -3, -10, 0, 1, 2, 9,
        -4, -6, -8, -9, 3, 5, 7, 8,
        -3, -5, -7, -9, 2, 4, 6, 8
    ];

    private readonly EtcTransfer _transfer;

    public EtcTextureCoder(TextureFormat format)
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
            case EtcTransfer.RgbEtc1UNorm:
                DecodeColor<TPixel, RgbEtc1Transfer>(source, destination, rowPitch);
                return;
            case EtcTransfer.RgbEtc2UNorm:
                DecodeColor<TPixel, RgbEtc2Transfer>(source, destination, rowPitch);
                return;
            case EtcTransfer.RgbEtc2Srgb:
                DecodeColor<TPixel, RgbEtc2Transfer>(source, destination, rowPitch, srgb: true);
                return;
            case EtcTransfer.RgbA1Etc2UNorm:
                DecodeColor<TPixel, RgbA1Etc2Transfer>(source, destination, rowPitch);
                return;
            case EtcTransfer.RgbA1Etc2Srgb:
                DecodeColor<TPixel, RgbA1Etc2Transfer>(source, destination, rowPitch, srgb: true);
                return;
            case EtcTransfer.RgbaEtc2EacUNorm:
                DecodeColor<TPixel, RgbaEtc2EacTransfer>(source, destination, rowPitch);
                return;
            case EtcTransfer.RgbaEtc2EacSrgb:
                DecodeColor<TPixel, RgbaEtc2EacTransfer>(source, destination, rowPitch, srgb: true);
                return;
            case EtcTransfer.R11EacUNorm:
                DecodeUnsignedEac<TPixel, R11EacTransfer>(source, destination, rowPitch);
                return;
            case EtcTransfer.R11EacSNorm:
                DecodeSignedEac<TPixel, R11EacSignedTransfer>(source, destination, rowPitch);
                return;
            case EtcTransfer.Rg11EacUNorm:
                DecodeUnsignedEac<TPixel, Rg11EacTransfer>(source, destination, rowPitch);
                return;
            case EtcTransfer.Rg11EacSNorm:
                DecodeSignedEac<TPixel, Rg11EacSignedTransfer>(source, destination, rowPitch);
                return;
            default:
                throw CreateUnsupportedFormatException(Format);
        }
    }

    private static void DecodeColor<TPixel, TTransfer>(ReadOnlySpan<byte> source, BitmapView<TPixel> destination, int rowPitch, bool srgb = false)
        where TPixel : unmanaged, IPixel<TPixel>
        where TTransfer : IEtcColorTransfer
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
                StoreBlock(block, blockX, blockY, destination, srgb);
                blockOffset = checked(blockOffset + TTransfer.BytesPerBlock);
            }

            rowOffset = checked(rowOffset + rowPitch);
        }
    }

    private static void DecodeUnsignedEac<TPixel, TTransfer>(ReadOnlySpan<byte> source, BitmapView<TPixel> destination, int rowPitch)
        where TPixel : unmanaged, IPixel<TPixel>
        where TTransfer : IUnsignedEacTransfer
    {
        var blockCountX = GetBlockCount(destination.Width);
        var blockCountY = GetBlockCount(destination.Height);
        Span<Rgba16UNorm> block = stackalloc Rgba16UNorm[TexelsPerBlock];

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

    private static void DecodeSignedEac<TPixel, TTransfer>(ReadOnlySpan<byte> source, BitmapView<TPixel> destination, int rowPitch)
        where TPixel : unmanaged, IPixel<TPixel>
        where TTransfer : ISignedEacTransfer
    {
        var blockCountX = GetBlockCount(destination.Width);
        var blockCountY = GetBlockCount(destination.Height);
        Span<Rgba16SNorm> block = stackalloc Rgba16SNorm[TexelsPerBlock];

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

    private interface IEtcColorTransfer
    {
        static abstract int BytesPerBlock { get; }

        static abstract void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination);
    }

    private readonly struct RgbEtc1Transfer : IEtcColorTransfer
    {
        public static int BytesPerBlock => 8;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination) =>
            DecodeEtcColorBlock(source, etc2: false, punchthrough: false, destination);
    }

    private readonly struct RgbEtc2Transfer : IEtcColorTransfer
    {
        public static int BytesPerBlock => 8;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination) =>
            DecodeEtcColorBlock(source, etc2: true, punchthrough: false, destination);
    }

    private readonly struct RgbA1Etc2Transfer : IEtcColorTransfer
    {
        public static int BytesPerBlock => 8;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination) =>
            DecodeEtcColorBlock(source, etc2: true, punchthrough: true, destination);
    }

    private readonly struct RgbaEtc2EacTransfer : IEtcColorTransfer
    {
        public static int BytesPerBlock => 16;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination) =>
            DecodeEtc2RgbaBlock(source, destination);
    }

    private interface IUnsignedEacTransfer
    {
        static abstract int BytesPerBlock { get; }

        static abstract void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba16UNorm> destination);
    }

    private readonly struct R11EacTransfer : IUnsignedEacTransfer
    {
        public static int BytesPerBlock => 8;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba16UNorm> destination) =>
            DecodeUnsignedEacRBlock(source, destination);
    }

    private readonly struct Rg11EacTransfer : IUnsignedEacTransfer
    {
        public static int BytesPerBlock => 16;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba16UNorm> destination) =>
            DecodeUnsignedEacRgBlock(source, destination);
    }

    private interface ISignedEacTransfer
    {
        static abstract int BytesPerBlock { get; }

        static abstract void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba16SNorm> destination);
    }

    private readonly struct R11EacSignedTransfer : ISignedEacTransfer
    {
        public static int BytesPerBlock => 8;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba16SNorm> destination) =>
            DecodeSignedEacRBlock(source, destination);
    }

    private readonly struct Rg11EacSignedTransfer : ISignedEacTransfer
    {
        public static int BytesPerBlock => 16;

        public static void DecodeBlock(ReadOnlySpan<byte> source, Span<Rgba16SNorm> destination) =>
            DecodeSignedEacRgBlock(source, destination);
    }

    private static void DecodeEtc2RgbaBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination)
    {
        DecodeEtcColorBlock(source[8..], etc2: true, punchthrough: false, destination);
        DecodeEtc2AlphaBlock(source[..8], destination);
    }

    private static void DecodeEtcColorBlock(
        ReadOnlySpan<byte> source,
        bool etc2,
        bool punchthrough,
        Span<Rgba8UNorm> destination)
    {
        var high = BinaryPrimitives.ReadUInt32BigEndian(source);
        var low = BinaryPrimitives.ReadUInt32BigEndian(source[4..]);
        var colors = new EtcColorBlock();

        if (punchthrough)
        {
            DecodeEtc2PunchthroughBlock(high, low, ref colors);
        }
        else if (etc2)
        {
            DecodeEtc2RgbBlock(high, low, ref colors);
        }
        else
        {
            DecodeDiffFlip(high, low, forceDifferential: false, transparentPunchthrough: false, ref colors);
        }

        for (var i = 0; i < TexelsPerBlock; i++)
        {
            ref readonly var color = ref colors[i];
            destination[i] = new Rgba8UNorm(color.Red, color.Green, color.Blue, color.Alpha);
        }
    }

    private static void DecodeEtc2RgbBlock(uint high, uint low, ref EtcColorBlock destination)
    {
        if (IsDifferentialMode(high) && TryGetInvalidDifferentialChannel(high, out var channel))
        {
            DecodeEtc2InvalidMode(high, low, channel, transparentPunchthrough: false, ref destination);
            return;
        }

        DecodeDiffFlip(high, low, forceDifferential: false, transparentPunchthrough: false, ref destination);
    }

    private static void DecodeEtc2PunchthroughBlock(uint high, uint low, ref EtcColorBlock destination)
    {
        var opaque = IsDifferentialMode(high);
        if (TryGetInvalidDifferentialChannel(high, out var channel))
        {
            if (channel == 2)
            {
                DecodeEtc2InvalidMode(high, low, channel, transparentPunchthrough: false, ref destination);
                return;
            }

            DecodeEtc2InvalidMode(high, low, channel, transparentPunchthrough: !opaque, ref destination);
            return;
        }

        DecodeDiffFlip(high, low, forceDifferential: true, transparentPunchthrough: !opaque, ref destination);
    }

    private static void DecodeEtc2InvalidMode(
        uint high,
        uint low,
        int invalidChannel,
        bool transparentPunchthrough,
        ref EtcColorBlock destination)
    {
        switch (invalidChannel)
        {
            case 0:
                Unstuff59Bits(high, low, out var tHigh, out var tLow);
                DecodeTMode(tHigh, tLow, transparentPunchthrough, ref destination);
                break;
            case 1:
                Unstuff58Bits(high, low, out var hHigh, out var hLow);
                DecodeHMode(hHigh, hLow, transparentPunchthrough, ref destination);
                break;
            case 2:
                Unstuff57Bits(high, low, out var pHigh, out var pLow);
                DecodePlanarMode(pHigh, pLow, ref destination);
                break;
        }
    }

    private static void DecodeDiffFlip(
        uint high,
        uint low,
        bool forceDifferential,
        bool transparentPunchthrough,
        ref EtcColorBlock destination)
    {
        var differential = forceDifferential || IsDifferentialMode(high);
        var flip = GetBitsHigh(high, 1, 32) != 0;
        var baseColors = new InlineArray2<EtcColor>();
        var tables = new InlineArray2<int>();
        tables[0] = (int)GetBitsHigh(high, 3, 39);
        tables[1] = (int)GetBitsHigh(high, 3, 36);

        if (differential)
        {
            var r0 = (int)GetBitsHigh(high, 5, 63);
            var g0 = (int)GetBitsHigh(high, 5, 55);
            var b0 = (int)GetBitsHigh(high, 5, 47);
            var r1 = r0 + SignExtend3((int)GetBitsHigh(high, 3, 58));
            var g1 = g0 + SignExtend3((int)GetBitsHigh(high, 3, 50));
            var b1 = b0 + SignExtend3((int)GetBitsHigh(high, 3, 42));
            baseColors[0] = new EtcColor(Expand5To8(r0), Expand5To8(g0), Expand5To8(b0));
            baseColors[1] = new EtcColor(Expand5To8(r1), Expand5To8(g1), Expand5To8(b1));
        }
        else
        {
            baseColors[0] = new EtcColor(
                Expand4To8((int)GetBitsHigh(high, 4, 63)),
                Expand4To8((int)GetBitsHigh(high, 4, 55)),
                Expand4To8((int)GetBitsHigh(high, 4, 47)));
            baseColors[1] = new EtcColor(
                Expand4To8((int)GetBitsHigh(high, 4, 59)),
                Expand4To8((int)GetBitsHigh(high, 4, 51)),
                Expand4To8((int)GetBitsHigh(high, 4, 43)));
        }

        for (var y = 0; y < BlockSize; y++)
        {
            for (var x = 0; x < BlockSize; x++)
            {
                var texel = (y * BlockSize) + x;
                var subblock = flip ? (y < 2 ? 0 : 1) : (x < 2 ? 0 : 1);
                var modifierIndex = SEtcUnscramble[GetEtcRawIndex(low, x, y)];
                if (transparentPunchthrough && modifierIndex == 1)
                {
                    destination[texel] = new EtcColor(0, 0, 0, 0);
                    continue;
                }

                var modifier = GetEtcModifier(tables[subblock], modifierIndex, transparentPunchthrough);
                ref readonly var baseColor = ref baseColors[subblock];
                destination[texel] = new EtcColor(
                    ClampToByte(baseColor.Red + modifier),
                    ClampToByte(baseColor.Green + modifier),
                    ClampToByte(baseColor.Blue + modifier));
            }
        }
    }

    private static void DecodePlanarMode(uint high, uint low, ref EtcColorBlock destination)
    {
        var origin = new EtcColor(
            Expand6To8((int)GetBitsHigh(high, 6, 63)),
            Expand7To8((int)GetBitsHigh(high, 7, 57)),
            Expand6To8((int)GetBitsHigh(high, 6, 50)));
        var horizontal = new EtcColor(
            Expand6To8((int)GetBitsHigh(high, 6, 44)),
            Expand7To8((int)GetBitsHigh(high, 7, 38)),
            Expand6To8((int)GetBits(low, 6, 31)));
        var vertical = new EtcColor(
            Expand6To8((int)GetBits(low, 6, 25)),
            Expand7To8((int)GetBits(low, 7, 19)),
            Expand6To8((int)GetBits(low, 6, 12)));

        for (var y = 0; y < BlockSize; y++)
        {
            for (var x = 0; x < BlockSize; x++)
            {
                destination[(y * BlockSize) + x] = new EtcColor(
                    ClampToByte(((x * (horizontal.Red - origin.Red)) + (y * (vertical.Red - origin.Red)) + (4 * origin.Red) + 2) >> 2),
                    ClampToByte(((x * (horizontal.Green - origin.Green)) + (y * (vertical.Green - origin.Green)) + (4 * origin.Green) + 2) >> 2),
                    ClampToByte(((x * (horizontal.Blue - origin.Blue)) + (y * (vertical.Blue - origin.Blue)) + (4 * origin.Blue) + 2) >> 2));
            }
        }
    }

    private static void DecodeHMode(uint high, uint low, bool transparentPunchthrough, ref EtcColorBlock destination)
    {
        var color0 = new EtcColor(
            Expand4To8((int)GetBitsHigh(high, 4, 57)),
            Expand4To8((int)GetBitsHigh(high, 4, 53)),
            Expand4To8((int)GetBitsHigh(high, 4, 49)));
        var color1 = new EtcColor(
            Expand4To8((int)GetBitsHigh(high, 4, 45)),
            Expand4To8((int)GetBitsHigh(high, 4, 41)),
            Expand4To8((int)GetBitsHigh(high, 4, 37)));
        var distance = (int)GetBitsHigh(high, 2, 33) << 1;
        if (GetBitsHigh(high, 12, 57) >= GetBitsHigh(high, 12, 45))
        {
            distance |= 1;
        }

        var paint = new InlineArray4<EtcColor>();
        BuildHModePaintColors(color0, color1, distance, paint);
        DecodeTOrHModeTexels(low, transparentPunchthrough, paint, ref destination);
    }

    private static void DecodeTMode(uint high, uint low, bool transparentPunchthrough, ref EtcColorBlock destination)
    {
        var color0 = new EtcColor(
            Expand4To8((int)GetBitsHigh(high, 4, 58)),
            Expand4To8((int)GetBitsHigh(high, 4, 54)),
            Expand4To8((int)GetBitsHigh(high, 4, 50)));
        var color1 = new EtcColor(
            Expand4To8((int)GetBitsHigh(high, 4, 46)),
            Expand4To8((int)GetBitsHigh(high, 4, 42)),
            Expand4To8((int)GetBitsHigh(high, 4, 38)));
        var distance = (int)GetBitsHigh(high, 3, 34);
        var paint = new InlineArray4<EtcColor>();
        BuildTModePaintColors(color0, color1, distance, paint);
        DecodeTOrHModeTexels(low, transparentPunchthrough, paint, ref destination);
    }

    private static void DecodeTOrHModeTexels(
        uint low,
        bool transparentPunchthrough,
        ReadOnlySpan<EtcColor> paint,
        ref EtcColorBlock destination)
    {
        for (var y = 0; y < BlockSize; y++)
        {
            for (var x = 0; x < BlockSize; x++)
            {
                var texel = (y * BlockSize) + x;
                var index = GetEtcRawIndex(low, x, y);
                if (transparentPunchthrough && index == 2)
                {
                    destination[texel] = new EtcColor(0, 0, 0, 0);
                    continue;
                }

                destination[texel] = paint[index];
            }
        }
    }

    private static void BuildHModePaintColors(EtcColor color0, EtcColor color1, int distanceIndex, Span<EtcColor> paint)
    {
        var distance = SEtcDistanceTable[distanceIndex];
        paint[0] = AddScalar(color0, distance);
        paint[1] = AddScalar(color0, -distance);
        paint[2] = AddScalar(color1, distance);
        paint[3] = AddScalar(color1, -distance);
    }

    private static void BuildTModePaintColors(EtcColor color0, EtcColor color1, int distanceIndex, Span<EtcColor> paint)
    {
        var distance = SEtcDistanceTable[distanceIndex];
        paint[0] = color0;
        paint[1] = AddScalar(color1, distance);
        paint[2] = color1;
        paint[3] = AddScalar(color1, -distance);
    }

    private static void DecodeEtc2AlphaBlock(ReadOnlySpan<byte> source, Span<Rgba8UNorm> destination)
    {
        var baseCodeword = source[0];
        var table = source[1] & 0xf;
        var multiplier = source[1] >> 4;
        for (var y = 0; y < BlockSize; y++)
        {
            for (var x = 0; x < BlockSize; x++)
            {
                var index = ReadEacIndex(source, x, y);
                var modifier = GetEacModifier(table, index) * multiplier;
                destination[(y * BlockSize) + x].Alpha = ClampToByte(baseCodeword + modifier);
            }
        }
    }

    private static void DecodeUnsignedEacRBlock(ReadOnlySpan<byte> source, Span<Rgba16UNorm> destination)
    {
        InitializeUnsignedEacBlock(destination);
        DecodeUnsignedEacComponent(source, component: 0, destination);
    }

    private static void DecodeUnsignedEacRgBlock(ReadOnlySpan<byte> source, Span<Rgba16UNorm> destination)
    {
        InitializeUnsignedEacBlock(destination);
        DecodeUnsignedEacComponent(source[..8], component: 0, destination);
        DecodeUnsignedEacComponent(source[8..], component: 1, destination);
    }

    private static void DecodeSignedEacRBlock(ReadOnlySpan<byte> source, Span<Rgba16SNorm> destination)
    {
        InitializeSignedEacBlock(destination);
        DecodeSignedEacComponent(source, component: 0, destination);
    }

    private static void DecodeSignedEacRgBlock(ReadOnlySpan<byte> source, Span<Rgba16SNorm> destination)
    {
        InitializeSignedEacBlock(destination);
        DecodeSignedEacComponent(source[..8], component: 0, destination);
        DecodeSignedEacComponent(source[8..], component: 1, destination);
    }

    private static void DecodeUnsignedEacComponent(ReadOnlySpan<byte> source, int component, Span<Rgba16UNorm> destination)
    {
        for (var y = 0; y < BlockSize; y++)
        {
            for (var x = 0; x < BlockSize; x++)
            {
                var texel = (y * BlockSize) + x;
                var index = ReadEacIndex(source, x, y);
                var decoded = Unsigned11ToUNorm16(DecodeUnsignedEac11(source[0], source[1], index));
                if (component == 0)
                {
                    destination[texel].Red = decoded;
                }
                else
                {
                    destination[texel].Green = decoded;
                }
            }
        }
    }

    private static void DecodeSignedEacComponent(ReadOnlySpan<byte> source, int component, Span<Rgba16SNorm> destination)
    {
        for (var y = 0; y < BlockSize; y++)
        {
            for (var x = 0; x < BlockSize; x++)
            {
                var texel = (y * BlockSize) + x;
                var index = ReadEacIndex(source, x, y);
                var decoded = Signed11ToSNorm16(DecodeSignedEac11(source[0], source[1], index));
                if (component == 0)
                {
                    destination[texel].Red = decoded;
                }
                else
                {
                    destination[texel].Green = decoded;
                }
            }
        }
    }

    private static int DecodeEacValue(EacBlockKind kind, int baseCodeword, int table, int multiplier, int index)
    {
        var term = GetEacTerm(kind, table, multiplier, index);
        return kind switch
        {
            EacBlockKind.Alpha8 => Math.Clamp(baseCodeword + term, 0, 255),
            EacBlockKind.Unsigned11 => Math.Clamp((baseCodeword * 8) + 4 + term, 0, 2047),
            EacBlockKind.Signed11 => Math.Clamp((baseCodeword * 8) + term, -1023, 1023),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    private static int GetEacTerm(EacBlockKind kind, int table, int multiplier, int index)
    {
        var modifier = GetEacModifier(table, index);
        return kind switch
        {
            EacBlockKind.Alpha8 => modifier * multiplier,
            EacBlockKind.Unsigned11 or EacBlockKind.Signed11 => multiplier == 0 ? modifier : modifier * multiplier * 8,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    private static int DecodeUnsignedEac11(byte baseCodeword, byte tableAndMultiplier, int index)
    {
        var table = tableAndMultiplier & 0xf;
        var multiplier = tableAndMultiplier >> 4;
        return DecodeEacValue(EacBlockKind.Unsigned11, baseCodeword, table, multiplier, index);
    }

    private static int DecodeSignedEac11(byte baseCodeword, byte tableAndMultiplier, int index)
    {
        var signedBase = unchecked((sbyte)baseCodeword);
        if (signedBase == sbyte.MinValue)
        {
            signedBase = -127;
        }

        var table = tableAndMultiplier & 0xf;
        var multiplier = tableAndMultiplier >> 4;
        return DecodeEacValue(EacBlockKind.Signed11, signedBase, table, multiplier, index);
    }

    private static void Unstuff57Bits(uint high, uint low, out uint planarHigh, out uint planarLow)
    {
        var ro = (int)GetBitsHigh(high, 6, 62);
        var go1 = (int)GetBitsHigh(high, 1, 56);
        var go2 = (int)GetBitsHigh(high, 6, 54);
        var bo1 = (int)GetBitsHigh(high, 1, 48);
        var bo2 = (int)GetBitsHigh(high, 2, 44);
        var bo3 = (int)GetBitsHigh(high, 3, 41);
        var rh1 = (int)GetBitsHigh(high, 5, 38);
        var rh2 = (int)GetBitsHigh(high, 1, 32);
        var gh = (int)GetBits(low, 7, 31);
        var bh = (int)GetBits(low, 6, 24);
        var rv = (int)GetBits(low, 6, 18);
        var gv = (int)GetBits(low, 7, 12);
        var bv = (int)GetBits(low, 6, 5);

        planarHigh = 0;
        planarLow = 0;
        PutBitsHigh(ref planarHigh, ro, 6, 63);
        PutBitsHigh(ref planarHigh, go1, 1, 57);
        PutBitsHigh(ref planarHigh, go2, 6, 56);
        PutBitsHigh(ref planarHigh, bo1, 1, 50);
        PutBitsHigh(ref planarHigh, bo2, 2, 49);
        PutBitsHigh(ref planarHigh, bo3, 3, 47);
        PutBitsHigh(ref planarHigh, rh1, 5, 44);
        PutBitsHigh(ref planarHigh, rh2, 1, 39);
        PutBitsHigh(ref planarHigh, gh, 7, 38);
        PutBits(ref planarLow, bh, 6, 31);
        PutBits(ref planarLow, rv, 6, 25);
        PutBits(ref planarLow, gv, 7, 19);
        PutBits(ref planarLow, bv, 6, 12);
    }

    private static void Unstuff58Bits(uint high, uint low, out uint hHigh, out uint hLow)
    {
        var part0 = (int)GetBitsHigh(high, 7, 62);
        var part1 = (int)GetBitsHigh(high, 2, 52);
        var part2 = (int)GetBitsHigh(high, 16, 49);
        var part3 = (int)GetBitsHigh(high, 1, 32);
        hHigh = 0;
        PutBitsHigh(ref hHigh, part0, 7, 57);
        PutBitsHigh(ref hHigh, part1, 2, 50);
        PutBitsHigh(ref hHigh, part2, 16, 48);
        PutBitsHigh(ref hHigh, part3, 1, 32);
        hLow = low;
    }

    private static void Unstuff59Bits(uint high, uint low, out uint tHigh, out uint tLow)
    {
        tHigh = high >> 1;
        PutBitsHigh(ref tHigh, (int)high, 1, 32);
        var r0a = (int)GetBitsHigh(high, 2, 60);
        PutBitsHigh(ref tHigh, r0a, 2, 58);
        PutBitsHigh(ref tHigh, 0, 5, 63);
        tLow = low;
    }

    private static bool TryGetInvalidDifferentialChannel(uint high, out int channel)
    {
        var r0 = (int)GetBitsHigh(high, 5, 63);
        var g0 = (int)GetBitsHigh(high, 5, 55);
        var b0 = (int)GetBitsHigh(high, 5, 47);
        var r1 = r0 + SignExtend3((int)GetBitsHigh(high, 3, 58));
        var g1 = g0 + SignExtend3((int)GetBitsHigh(high, 3, 50));
        var b1 = b0 + SignExtend3((int)GetBitsHigh(high, 3, 42));
        if ((uint)r1 > 31)
        {
            channel = 0;
            return true;
        }

        if ((uint)g1 > 31)
        {
            channel = 1;
            return true;
        }

        if ((uint)b1 > 31)
        {
            channel = 2;
            return true;
        }

        channel = -1;
        return false;
    }

    private static uint GetBits(uint source, int size, int startPosition) =>
        (source >> (startPosition - size + 1)) & ((1u << size) - 1u);

    private static uint GetBitsHigh(uint source, int size, int startPosition) =>
        (source >> (startPosition - size - 31)) & ((1u << size) - 1u);

    private static void PutBits(ref uint destination, int data, int size, int startPosition)
    {
        var shift = startPosition - size + 1;
        var mask = ((1u << size) - 1u) << shift;
        destination = (destination & ~mask) | (((uint)data << shift) & mask);
    }

    private static void PutBitsHigh(ref uint destination, int data, int size, int startPosition)
    {
        var shift = startPosition - size - 31;
        var mask = ((1u << size) - 1u) << shift;
        destination = (destination & ~mask) | (((uint)data << shift) & mask);
    }

    private static int GetEtcRawIndex(uint low, int x, int y)
    {
        var shift = (x * BlockSize) + y;
        return (int)((((low >> (shift + 16)) & 1u) << 1) | ((low >> shift) & 1u));
    }

    private static int ReadEacIndex(ReadOnlySpan<byte> source, int x, int y)
    {
        var order = (x * BlockSize) + y;
        var bitPosition = order * 3;
        var byteOffset = 2 + (bitPosition / 8);
        var bitOffset = bitPosition & 7;
        var value = 0;
        for (var i = 0; i < 3; i++)
        {
            var sourceBit = 7 - bitOffset;
            value |= ((source[byteOffset] >> sourceBit) & 1) << (2 - i);
            bitOffset++;
            if (bitOffset > 7)
            {
                bitOffset = 0;
                byteOffset++;
            }
        }

        return value;
    }

    private static int GetEtcModifier(int table, int index, bool transparentPunchthrough) =>
        transparentPunchthrough && (index == 1 || index == 2)
            ? 0
            : SEtcModifierTable[(table * 4) + index];

    private static int GetEacModifier(int table, int index) => SEacModifierTable[(table * 8) + index];

    private static bool IsDifferentialMode(uint high) => GetBitsHigh(high, 1, 33) != 0;

    private static int SignExtend3(int value) => (value & 0x4) != 0 ? value - 8 : value;

    private static byte Expand4To8(int value) => (byte)((value << 4) | value);

    private static byte Expand5To8(int value) => (byte)((value << 3) | (value >> 2));

    private static byte Expand6To8(int value) => (byte)((value << 2) | (value >> 4));

    private static byte Expand7To8(int value) => (byte)((value << 1) | (value >> 6));

    private static EtcColor AddScalar(EtcColor color, int value) => new(
        ClampToByte(color.Red + value),
        ClampToByte(color.Green + value),
        ClampToByte(color.Blue + value),
        color.Alpha);

    private static byte ClampToByte(int value)
    {
        if (value <= byte.MinValue)
        {
            return byte.MinValue;
        }

        return value >= byte.MaxValue ? byte.MaxValue : (byte)value;
    }

    private static int DivRound(int value, int divisor) => value >= 0
        ? (value + (divisor / 2)) / divisor
        : (value - (divisor / 2)) / divisor;

    private static ushort Unsigned11ToUNorm16(int value) =>
        (ushort)DivRound(Math.Clamp(value, 0, 2047) * ushort.MaxValue, 2047);

    private static short Signed11ToSNorm16(int value) =>
        (short)DivRound(Math.Clamp(value, -1023, 1023) * short.MaxValue, 1023);

    private static void InitializeUnsignedEacBlock(Span<Rgba16UNorm> destination)
    {
        for (var i = 0; i < TexelsPerBlock; i++)
        {
            destination[i] = new Rgba16UNorm(0, 0, 0, ushort.MaxValue);
        }
    }

    private static void InitializeSignedEacBlock(Span<Rgba16SNorm> destination)
    {
        for (var i = 0; i < TexelsPerBlock; i++)
        {
            destination[i] = new Rgba16SNorm(0, 0, 0, short.MaxValue);
        }
    }

    private static void StoreBlock<TPixel>(
        ReadOnlySpan<Rgba8UNorm> block,
        int blockX,
        int blockY,
        BitmapView<TPixel> destination,
        bool srgb)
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

                var color = block[rowBlockOffset++];
                destinationRow[destinationX] = srgb ? RgbaColorConversions.FromSrgbStorage<TPixel>(color) : TPixel.FromRgba8UNorm(color);
                destinationX++;
            }

            blockOffset += BlockSize;
        }
    }

    private static void StoreBlock<TPixel>(
        ReadOnlySpan<Rgba16UNorm> block,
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

                destinationRow[destinationX] = TPixel.FromRgba16UNorm(block[rowBlockOffset++]);
                destinationX++;
            }

            blockOffset += BlockSize;
        }
    }

    private static void StoreBlock<TPixel>(
        ReadOnlySpan<Rgba16SNorm> block,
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

                destinationRow[destinationX] = TPixel.FromRgba16SNorm(block[rowBlockOffset++]);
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
            throw new ArgumentException("Source span is too small for the encoded ETC/EAC texture.", nameof(source));
        }
    }

    private static int GetBlockCount(int size) => (size + BlockSize - 1) / BlockSize;

    private static bool TryGetTransfer(TextureFormat format, out EtcTransfer transfer)
    {
        if (format == TextureFormats.RgbEtc1UNorm)
        {
            transfer = EtcTransfer.RgbEtc1UNorm;
            return true;
        }

        if (format == TextureFormats.RgbEtc2UNorm)
        {
            transfer = EtcTransfer.RgbEtc2UNorm;
            return true;
        }

        if (format == TextureFormats.RgbEtc2Srgb)
        {
            transfer = EtcTransfer.RgbEtc2Srgb;
            return true;
        }

        if (format == TextureFormats.RgbA1Etc2UNorm)
        {
            transfer = EtcTransfer.RgbA1Etc2UNorm;
            return true;
        }

        if (format == TextureFormats.RgbA1Etc2Srgb)
        {
            transfer = EtcTransfer.RgbA1Etc2Srgb;
            return true;
        }

        if (format == TextureFormats.RgbaEtc2EacUNorm)
        {
            transfer = EtcTransfer.RgbaEtc2EacUNorm;
            return true;
        }

        if (format == TextureFormats.RgbaEtc2EacSrgb)
        {
            transfer = EtcTransfer.RgbaEtc2EacSrgb;
            return true;
        }

        if (format == TextureFormats.R11EacUNorm)
        {
            transfer = EtcTransfer.R11EacUNorm;
            return true;
        }

        if (format == TextureFormats.R11EacSNorm)
        {
            transfer = EtcTransfer.R11EacSNorm;
            return true;
        }

        if (format == TextureFormats.Rg11EacUNorm)
        {
            transfer = EtcTransfer.Rg11EacUNorm;
            return true;
        }

        if (format == TextureFormats.Rg11EacSNorm)
        {
            transfer = EtcTransfer.Rg11EacSNorm;
            return true;
        }

        transfer = default;
        return false;
    }

    private static NotSupportedException CreateUnsupportedFormatException(TextureFormat format) =>
        new($"ETC/EAC texture coder does not support texture format '{format.Name}'.");

    private enum EacBlockKind
    {
        Alpha8,
        Unsigned11,
        Signed11
    }

    private enum EtcTransfer
    {
        RgbEtc1UNorm,
        RgbEtc2UNorm,
        RgbEtc2Srgb,
        RgbA1Etc2UNorm,
        RgbA1Etc2Srgb,
        RgbaEtc2EacUNorm,
        RgbaEtc2EacSrgb,
        R11EacUNorm,
        R11EacSNorm,
        Rg11EacUNorm,
        Rg11EacSNorm
    }

    private readonly record struct EtcColor(byte Red, byte Green, byte Blue, byte Alpha = byte.MaxValue);

    [InlineArray(TexelsPerBlock)]
    private struct EtcColorBlock
    {
        private EtcColor _element0;
    }
}
