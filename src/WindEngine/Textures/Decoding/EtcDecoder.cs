// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using WindEngine.Textures.Formats;
using WindEngine.Textures.Pixels;

namespace WindEngine.Textures.Decoding;

internal static class EtcDecoder
{
    private const int BlockSize = 4;

    private static readonly int[] SEtcUnscramble = [2, 3, 1, 0];
    private static readonly int[] SEtcDistanceTable = [3, 6, 11, 16, 23, 32, 41, 64];

    internal static void DecodeEtc1(uint high, uint low, Span<Rgba8> destination) =>
        DecodeDiffFlip(high, low, forceDifferential: false, transparentPunchthrough: false, destination);

    internal static void DecodeEtc2(ReadOnlySpan<byte> source, bool punchthrough, Span<Rgba8> destination)
    {
        uint high = BinaryPrimitives.ReadUInt32BigEndian(source);
        uint low = BinaryPrimitives.ReadUInt32BigEndian(source[4..]);
        if (punchthrough) DecodeEtc2PunchthroughBlock(high, low, destination);
        else DecodeEtc2RgbBlock(high, low, destination);
    }

    private static void DecodeEtc2RgbBlock(uint high, uint low, Span<Rgba8> destination)
    {
        if (IsDifferentialMode(high) && TryGetInvalidDifferentialChannel(high, out var channel))
        {
            DecodeEtc2InvalidMode(high, low, channel, transparentPunchthrough: false, destination);
            return;
        }

        DecodeDiffFlip(high, low, forceDifferential: false, transparentPunchthrough: false, destination);
    }

    private static void DecodeEtc2PunchthroughBlock(uint high, uint low, Span<Rgba8> destination)
    {
        var opaque = IsDifferentialMode(high);
        if (TryGetInvalidDifferentialChannel(high, out var channel))
        {
            if (channel == 2)
            {
                DecodeEtc2InvalidMode(high, low, channel, transparentPunchthrough: false, destination);
                return;
            }

            DecodeEtc2InvalidMode(high, low, channel, transparentPunchthrough: !opaque, destination);
            return;
        }

        DecodeDiffFlip(high, low, forceDifferential: true, transparentPunchthrough: !opaque, destination);
    }

    private static void DecodeEtc2InvalidMode(
        uint high,
        uint low,
        int invalidChannel,
        bool transparentPunchthrough,
        Span<Rgba8> destination)
    {
        switch (invalidChannel)
        {
            case 0:
                Unstuff59Bits(high, low, out var tHigh, out var tLow);
                DecodeTMode(tHigh, tLow, transparentPunchthrough, destination);
                break;
            case 1:
                Unstuff58Bits(high, low, out var hHigh, out var hLow);
                DecodeHMode(hHigh, hLow, transparentPunchthrough, destination);
                break;
            case 2:
                Unstuff57Bits(high, low, out var pHigh, out var pLow);
                DecodePlanarMode(pHigh, pLow, destination);
                break;
        }
    }

    private static void DecodeDiffFlip(
        uint high,
        uint low,
        bool forceDifferential,
        bool transparentPunchthrough,
        Span<Rgba8> destination)
    {
        var differential = forceDifferential || IsDifferentialMode(high);
        var flip = GetBitsHigh(high, 1, 32) != 0;
        var baseColors = new SubblockColors();
        var tables = new SubblockTables();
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
            baseColors[0] = new Rgba8(Expand5To8(r0), Expand5To8(g0), Expand5To8(b0));
            baseColors[1] = new Rgba8(Expand5To8(r1), Expand5To8(g1), Expand5To8(b1));
        }
        else
        {
            baseColors[0] = new Rgba8(
                Expand4To8((int)GetBitsHigh(high, 4, 63)),
                Expand4To8((int)GetBitsHigh(high, 4, 55)),
                Expand4To8((int)GetBitsHigh(high, 4, 47)));
            baseColors[1] = new Rgba8(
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
                    destination[texel] = new Rgba8(0, 0, 0, 0);
                    continue;
                }

                var modifier = GetEtcModifier(tables[subblock], modifierIndex, transparentPunchthrough);
                ref readonly var baseColor = ref baseColors[subblock];
                destination[texel] = new Rgba8(
                    ClampToByte(baseColor.Red + modifier),
                    ClampToByte(baseColor.Green + modifier),
                    ClampToByte(baseColor.Blue + modifier));
            }
        }
    }

    private static void DecodePlanarMode(uint high, uint low, Span<Rgba8> destination)
    {
        var origin = new Rgba8(
            Expand6To8((int)GetBitsHigh(high, 6, 63)),
            Expand7To8((int)GetBitsHigh(high, 7, 57)),
            Expand6To8((int)GetBitsHigh(high, 6, 50)));
        var horizontal = new Rgba8(
            Expand6To8((int)GetBitsHigh(high, 6, 44)),
            Expand7To8((int)GetBitsHigh(high, 7, 38)),
            Expand6To8((int)GetBits(low, 6, 31)));
        var vertical = new Rgba8(
            Expand6To8((int)GetBits(low, 6, 25)),
            Expand7To8((int)GetBits(low, 7, 19)),
            Expand6To8((int)GetBits(low, 6, 12)));

        for (var y = 0; y < BlockSize; y++)
        {
            for (var x = 0; x < BlockSize; x++)
            {
                destination[(y * BlockSize) + x] = new Rgba8(
                    ClampToByte(((x * (horizontal.Red - origin.Red)) + (y * (vertical.Red - origin.Red)) + (4 * origin.Red) + 2) >> 2),
                    ClampToByte(((x * (horizontal.Green - origin.Green)) + (y * (vertical.Green - origin.Green)) + (4 * origin.Green) + 2) >> 2),
                    ClampToByte(((x * (horizontal.Blue - origin.Blue)) + (y * (vertical.Blue - origin.Blue)) + (4 * origin.Blue) + 2) >> 2));
            }
        }
    }

    private static void DecodeHMode(uint high, uint low, bool transparentPunchthrough, Span<Rgba8> destination)
    {
        var color0 = new Rgba8(
            Expand4To8((int)GetBitsHigh(high, 4, 57)),
            Expand4To8((int)GetBitsHigh(high, 4, 53)),
            Expand4To8((int)GetBitsHigh(high, 4, 49)));
        var color1 = new Rgba8(
            Expand4To8((int)GetBitsHigh(high, 4, 45)),
            Expand4To8((int)GetBitsHigh(high, 4, 41)),
            Expand4To8((int)GetBitsHigh(high, 4, 37)));
        var distance = (int)GetBitsHigh(high, 2, 33) << 1;
        if (GetBitsHigh(high, 12, 57) >= GetBitsHigh(high, 12, 45))
        {
            distance |= 1;
        }

        var paint = new PaintColors();
        BuildHModePaintColors(color0, color1, distance, paint.AsSpan());
        DecodeTOrHModeTexels(low, transparentPunchthrough, paint.AsReadOnlySpan(), destination);
    }

    private static void DecodeTMode(uint high, uint low, bool transparentPunchthrough, Span<Rgba8> destination)
    {
        var color0 = new Rgba8(
            Expand4To8((int)GetBitsHigh(high, 4, 58)),
            Expand4To8((int)GetBitsHigh(high, 4, 54)),
            Expand4To8((int)GetBitsHigh(high, 4, 50)));
        var color1 = new Rgba8(
            Expand4To8((int)GetBitsHigh(high, 4, 46)),
            Expand4To8((int)GetBitsHigh(high, 4, 42)),
            Expand4To8((int)GetBitsHigh(high, 4, 38)));
        var distance = (int)GetBitsHigh(high, 3, 34);
        var paint = new PaintColors();
        BuildTModePaintColors(color0, color1, distance, paint.AsSpan());
        DecodeTOrHModeTexels(low, transparentPunchthrough, paint.AsReadOnlySpan(), destination);
    }

    private static void DecodeTOrHModeTexels(
        uint low,
        bool transparentPunchthrough,
        ReadOnlySpan<Rgba8> paint,
        Span<Rgba8> destination)
    {
        for (var y = 0; y < BlockSize; y++)
        {
            for (var x = 0; x < BlockSize; x++)
            {
                var texel = (y * BlockSize) + x;
                var index = GetEtcRawIndex(low, x, y);
                if (transparentPunchthrough && index == 2)
                {
                    destination[texel] = new Rgba8(0, 0, 0, 0);
                    continue;
                }

                destination[texel] = BclCompat.ReadAt(paint,index);
            }
        }
    }

    private static void BuildHModePaintColors(Rgba8 color0, Rgba8 color1, int distanceIndex, Span<Rgba8> paint)
    {
        var distance = SEtcDistanceTable[distanceIndex];
        paint[0] = AddScalar(color0, distance);
        paint[1] = AddScalar(color0, -distance);
        paint[2] = AddScalar(color1, distance);
        paint[3] = AddScalar(color1, -distance);
    }

    private static void BuildTModePaintColors(Rgba8 color0, Rgba8 color1, int distanceIndex, Span<Rgba8> paint)
    {
        var distance = SEtcDistanceTable[distanceIndex];
        paint[0] = color0;
        paint[1] = AddScalar(color1, distance);
        paint[2] = color1;
        paint[3] = AddScalar(color1, -distance);
    }

    internal static void DecodeEtc2AlphaBlock(ReadOnlySpan<byte> source, Span<Rgba8> destination)
    {
        ulong selectors = BinaryPrimitives.ReadUInt64BigEndian(source);
        var baseCodeword = BclCompat.ReadAt(source,0);
        var table = BclCompat.ReadAt(source,1) & 0xf;
        var multiplier = BclCompat.ReadAt(source,1) >> 4;
        for (var y = 0; y < BlockSize; y++)
        {
            for (var x = 0; x < BlockSize; x++)
            {
                var index = (int)(selectors >> (45 - (x * 4 + y) * 3)) & 7;
                var modifier = GetEacModifier(table, index) * multiplier;
                destination[(y * BlockSize) + x].Alpha = ClampToByte(baseCodeword + modifier);
            }
        }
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

    private static int GetEtcModifier(int table, int index, bool transparentPunchthrough) =>
        transparentPunchthrough && (index == 1 || index == 2)
            ? 0
            : BclCompat.ReadAt(EtcTables.Modifiers,(table * 4) + index);

    private static int GetEacModifier(int table, int index) => BclCompat.ReadAt(EtcTables.EacModifiers,(table * 8) + index);

    private static bool IsDifferentialMode(uint high) => GetBitsHigh(high, 1, 33) != 0;

    private static int SignExtend3(int value) => (value & 0x4) != 0 ? value - 8 : value;

    private static byte Expand4To8(int value) => (byte)((value << 4) | value);

    private static byte Expand5To8(int value) => (byte)((value << 3) | (value >> 2));

    private static byte Expand6To8(int value) => (byte)((value << 2) | (value >> 4));

    private static byte Expand7To8(int value) => (byte)((value << 1) | (value >> 6));

    private static Rgba8 AddScalar(Rgba8 color, int value) => new(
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

#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct SubblockColors
    {
        private Rgba8 element0, element1;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<Rgba8> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, 2);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly global::System.ReadOnlySpan<Rgba8> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), 2);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref Rgba8 this[int index] => ref AsSpan()[index];
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<Rgba8> this[global::System.Range range] => AsSpan()[range];
    }
#else
    [InlineArray(2)]
    private struct SubblockColors
    {
        private Rgba8 first;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public Span<Rgba8> AsSpan() => this;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly ReadOnlySpan<Rgba8> AsReadOnlySpan() => this;
    }
#endif

#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct SubblockTables
    {
        private int element0, element1;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<int> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, 2);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly global::System.ReadOnlySpan<int> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), 2);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref int this[int index] => ref AsSpan()[index];
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<int> this[global::System.Range range] => AsSpan()[range];
    }
#else
    [InlineArray(2)]
    private struct SubblockTables
    {
        private int first;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public Span<int> AsSpan() => this;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly ReadOnlySpan<int> AsReadOnlySpan() => this;
    }
#endif

#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct PaintColors
    {
        private Rgba8 element0, element1, element2, element3;

        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<Rgba8> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, 4);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly global::System.ReadOnlySpan<Rgba8> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), 4);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref Rgba8 this[int index] => ref AsSpan()[index];
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public global::System.Span<Rgba8> this[global::System.Range range] => AsSpan()[range];
    }
#else
    [InlineArray(4)]
    private struct PaintColors
    {
        private Rgba8 first;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public Span<Rgba8> AsSpan() => this;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly ReadOnlySpan<Rgba8> AsReadOnlySpan() => this;
    }
#endif
}
