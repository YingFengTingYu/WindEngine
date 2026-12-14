// Decode-only subset adapted from TextureCompressor e877929d16fed467222f91c121f895badf6c3d0e.
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using WindEngine.Textures.Pixels;

namespace WindEngine.Textures.Decoding;

internal static class AtcDecoder
{
    internal static void DecodeColor(ReadOnlySpan<byte> source, Span<Rgba8> destination)
    {
        var color0 = BinaryPrimitives.ReadUInt16LittleEndian(source);
        var color1 = BinaryPrimitives.ReadUInt16LittleEndian(source[2..]);
        var palette = new BlockPalette();
        BuildColorPalette(color0, color1, palette.AsSpan());

        var indices = BinaryPrimitives.ReadUInt32LittleEndian(source[4..]);
        for (var i = 0; i < 16; i++)
        {
            destination[i] = palette[(int)((indices >> (i * 2)) & 0x3u)];
        }
    }

    private static void BuildColorPalette(ushort color0, ushort color1, Span<Rgba8> palette)
    {
        var c1 = UnpackRgb565(color1);
        if ((color0 & 0x8000) == 0)
        {
            var c0 = UnpackRgb555(color0);
            palette[0] = c0;
            palette[1] = Interpolate(c0, c1, 5, 3, 8);
            palette[2] = Interpolate(c0, c1, 3, 5, 8);
            palette[3] = c1;
            return;
        }

        var c2 = UnpackRgb555((ushort)(color0 & 0x7fff));
        palette[0] = new Rgba8(0, 0, 0);
        palette[1] = SubtractQuarter(c2, c1);
        palette[2] = c2;
        palette[3] = c1;
    }

    private static Rgba8 Interpolate(Rgba8 a, Rgba8 b, int weightA, int weightB, int divisor) =>
        new(
            (byte)(((weightA * a.Red) + (weightB * b.Red)) / divisor),
            (byte)(((weightA * a.Green) + (weightB * b.Green)) / divisor),
            (byte)(((weightA * a.Blue) + (weightB * b.Blue)) / divisor));

    private static Rgba8 SubtractQuarter(Rgba8 value, Rgba8 subtrahend) =>
        new(
            SubtractQuarter(value.Red, subtrahend.Red),
            SubtractQuarter(value.Green, subtrahend.Green),
            SubtractQuarter(value.Blue, subtrahend.Blue));

    private static byte SubtractQuarter(byte value, byte subtrahend) =>
        (byte)Math.Max(0, value - (subtrahend / 4));

    private static Rgba8 UnpackRgb555(ushort value)
    {
        var red = (value >> 10) & 0x1f;
        var green = (value >> 5) & 0x1f;
        var blue = value & 0x1f;
        return new Rgba8(Expand5(red), Expand5(green), Expand5(blue));
    }

    private static Rgba8 UnpackRgb565(ushort value)
    {
        var red = (value >> 11) & 0x1f;
        var green = (value >> 5) & 0x3f;
        var blue = value & 0x1f;
        return new Rgba8(Expand5(red), Expand6(green), Expand5(blue));
    }

    private static byte Expand5(int value) => (byte)((value << 3) | (value >> 2));

    private static byte Expand6(int value) => (byte)((value << 2) | (value >> 4));

#if NETSTANDARD2_1
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct BlockPalette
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
    private struct BlockPalette
    {
        private Rgba8 first;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public Span<Rgba8> AsSpan() => this;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly ReadOnlySpan<Rgba8> AsReadOnlySpan() => this;
    }
#endif
}
