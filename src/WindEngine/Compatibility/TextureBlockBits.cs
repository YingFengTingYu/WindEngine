#if NETSTANDARD2_1
using System.Buffers.Binary;

namespace WindEngine.Compatibility;

// Exactly the operations needed for the 128-bit ASTC and BPTC texture blocks.
internal readonly struct TextureBlockBits(ulong low, ulong high)
{
    private readonly ulong low = low;
    private readonly ulong high = high;
    public static TextureBlockBits Zero => default;
    public static TextureBlockBits One => new(1, 0);
    public static TextureBlockBits MaxValue => new(ulong.MaxValue, ulong.MaxValue);

    public static TextureBlockBits ReadLittleEndian(ReadOnlySpan<byte> bytes) =>
        new(BinaryPrimitives.ReadUInt64LittleEndian(bytes), BinaryPrimitives.ReadUInt64LittleEndian(bytes[8..]));

    public static implicit operator TextureBlockBits(ulong value) => new(value, 0);
    public static explicit operator ulong(TextureBlockBits value) => value.low;
    public static explicit operator int(TextureBlockBits value) => unchecked((int)value.low);
    public static TextureBlockBits operator &(TextureBlockBits a, TextureBlockBits b) => new(a.low & b.low, a.high & b.high);
    public static TextureBlockBits operator |(TextureBlockBits a, TextureBlockBits b) => new(a.low | b.low, a.high | b.high);
    public override bool Equals(object value) => value is TextureBlockBits block && this == block;
    public override int GetHashCode() => HashCode.Combine(low, high);
    public static bool operator ==(TextureBlockBits a, TextureBlockBits b) => a.low == b.low && a.high == b.high;
    public static bool operator !=(TextureBlockBits a, TextureBlockBits b) => !(a == b);
    public static TextureBlockBits operator -(TextureBlockBits a, TextureBlockBits b) =>
        new(unchecked(a.low - b.low), unchecked(a.high - b.high - (a.low < b.low ? 1UL : 0UL)));

    public static TextureBlockBits operator >>(TextureBlockBits x, int shift)
    {
        shift &= 127;
        if (shift == 0) return x;
        return shift >= 64 ? new(x.high >> (shift - 64), 0)
            : new((x.low >> shift) | (x.high << (64 - shift)), x.high >> shift);
    }

    public static TextureBlockBits operator <<(TextureBlockBits x, int shift)
    {
        shift &= 127;
        if (shift == 0) return x;
        return shift >= 64 ? new(0, x.low << (shift - 64))
            : new(x.low << shift, (x.high << shift) | (x.low >> (64 - shift)));
    }
}

internal static class TextureHalf
{
    public static float ToSingle(ushort bits)
    {
        int exponent = (bits >> 10) & 31;
        int fraction = bits & 1023;
        int sign = (bits & 0x8000) << 16;
        if (exponent == 0)
        {
            // Zero and all binary16 subnormals are exactly representable as binary32.
            float magnitude = fraction * (1f / (1 << 24));
            return sign != 0 ? -magnitude : magnitude;
        }
        if (exponent == 31) return BitConverter.Int32BitsToSingle(sign | 0x7F800000 | (fraction << 13));
        return BitConverter.Int32BitsToSingle(sign | ((exponent + 112) << 23) | (fraction << 13));
    }

    // Round the normalized 16-bit LDR value to binary16, with ties to even.
    public static float RoundNormalized(ushort value)
    {
        float single = value / 65535f;
        if (value == 0) return 0;
        int bits = BitConverter.SingleToInt32Bits(single);
        int exponent = ((bits >> 23) & 255) - 112;
        int fraction = bits & 0x7FFFFF;
        int shift = 13;
        if (exponent <= 0)
        {
            fraction |= 0x800000;
            shift += 1 - exponent;
            exponent = 0;
        }
        int rounded = (fraction + ((1 << (shift - 1)) - 1) + ((fraction >> shift) & 1)) >> shift;
        return ToSingle((ushort)((exponent << 10) + rounded));
    }
}
#endif
