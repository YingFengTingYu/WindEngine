using System.Runtime.InteropServices;

namespace WindEngine.Textures.Pixels;

// Four consecutive channels in storage order, independent of CPU endianness.
[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct Rgba8(byte red, byte green, byte blue, byte alpha = 255)
{
    public byte Red = red;
    public byte Green = green;
    public byte Blue = blue;
    public byte Alpha = alpha;

    // BC6H and ASTC HDR retain their floating-point precision up to the final RGBA8 store.
    internal static byte Quantize(float value) =>
        float.IsNaN(value) ? (byte)0 : (byte)MathF.Round(Math.Clamp(value, 0f, 1f) * 255f);
}
