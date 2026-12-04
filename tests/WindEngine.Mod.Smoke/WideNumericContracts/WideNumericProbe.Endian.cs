using System;
using System.Buffers.Binary;
using System.Numerics;

public static partial class WideNumericProbe
{
    public static void WideEndian()
    {
        var signed = new Int128(0x8123456789ABCDEFUL, 0x1020304050607080UL);
        var unsigned = new UInt128(0x0123456789ABCDEFUL, 0x1020304050607080UL);
        byte[] buffer = new byte[18];
        var valueBytes = buffer.AsSpan(1, 16);
        BinaryPrimitives.WriteInt128BigEndian(valueBytes, signed);
        Console.WriteLine(Convert.ToHexString(buffer));
        Console.WriteLine(BinaryPrimitives.ReadInt128BigEndian(valueBytes) == signed);
        Console.WriteLine(BinaryPrimitives.ReadInt128LittleEndian(valueBytes) == BinaryPrimitives.ReverseEndianness(signed));
        BinaryPrimitives.WriteUInt128LittleEndian(valueBytes, unsigned);
        Console.WriteLine(Convert.ToHexString(buffer));
        Console.WriteLine(BinaryPrimitives.TryReadUInt128LittleEndian(valueBytes, out var read) && read == unsigned);
        Console.WriteLine(BinaryPrimitives.TryReadUInt128BigEndian(valueBytes.Slice(1), out var shortRead));
        Console.WriteLine(shortRead == UInt128.Zero);
        Console.WriteLine(BinaryPrimitives.TryWriteInt128LittleEndian(valueBytes.Slice(1), signed));
        Console.WriteLine(BinaryPrimitives.ReadUInt128LittleEndian(valueBytes) == unsigned);
        var half = BitConverter.UInt16BitsToHalf(0xFE2A);
        BinaryPrimitives.WriteHalfBigEndian(valueBytes, half);
        Console.WriteLine(BitConverter.HalfToUInt16Bits(BinaryPrimitives.ReadHalfBigEndian(valueBytes)));
        Console.WriteLine(BitConverter.HalfToUInt16Bits(BinaryPrimitives.ReadHalfLittleEndian(valueBytes)));
    }

    public static void WideGenericEndian()
    {
        var signed = new Int128(0x8123456789ABCDEFUL, 0x1020304050607080UL);
        var unsigned = new UInt128(0x0123456789ABCDEFUL, 0x1020304050607080UL);
        byte[] buffer = new byte[18];
        var valueBytes = buffer.AsSpan(1, 16);
        Console.WriteLine(GenericWriteBig(signed, valueBytes, out int written));
        Console.WriteLine(written);
        Console.WriteLine(Convert.ToHexString(buffer));
        Console.WriteLine(GenericReadBig(valueBytes, false, out Int128 signedRead) && signedRead == signed);
        Console.WriteLine(GenericReadBig(valueBytes, true, out signedRead));
        Console.WriteLine(signedRead == Int128.Zero);
        Console.WriteLine(GenericReadBig(new byte[] { 0xFE }, false, out signedRead));
        Console.WriteLine(signedRead.ToString(Invariant));
        Console.WriteLine(GenericReadBig(new byte[] { 0xFE }, false, out UInt128 unsignedRead));
        Console.WriteLine(unsignedRead == UInt128.Zero);
        Console.WriteLine(GenericWriteLittle(unsigned, valueBytes, out written));
        Console.WriteLine(written);
        Console.WriteLine(Convert.ToHexString(buffer));
        Console.WriteLine(GenericReadLittle<UInt128>(valueBytes, true) == unsigned);
        Console.WriteLine(GenericWriteLittle(unsigned, valueBytes.Slice(1), out written));
        Console.WriteLine(written);
        Console.WriteLine(GenericByteCount(signed));
        Console.WriteLine(GenericShortestBits(signed));
        Console.WriteLine(GenericShortestBits(unsigned));
    }

    public static void WideReverseOverlap()
    {
        var first = new Int128(0x0011223344556677UL, 0x8899AABBCCDDEEFFUL);
        var second = new Int128(0x1020304050607080UL, 0x91A1B1C1D1E1F101UL);
        var third = new Int128(0x0706050403020100UL, 0x1716151413121110UL);
        var firstReversed = new Int128(0xFFEEDDCCBBAA9988UL, 0x7766554433221100UL);
        var secondReversed = new Int128(0x01F1E1D1C1B1A191UL, 0x8070605040302010UL);
        var thirdReversed = new Int128(0x1011121314151617UL, 0x0001020304050607UL);

        Int128[] overlap = [first, second, third, Int128.One];
        BinaryPrimitives.ReverseEndianness((ReadOnlySpan<Int128>)overlap.AsSpan(0, 3), overlap.AsSpan(1));
        Console.WriteLine(overlap[0] == first && overlap[1] == firstReversed &&
            overlap[2] == secondReversed && overlap[3] == thirdReversed);
        BinaryPrimitives.ReverseEndianness((ReadOnlySpan<Int128>)overlap.AsSpan(1), overlap.AsSpan(0, 3));
        Console.WriteLine(overlap[0] == first && overlap[1] == second &&
            overlap[2] == third && overlap[3] == thirdReversed);
        var same = overlap.AsSpan(1, 2);
        BinaryPrimitives.ReverseEndianness((ReadOnlySpan<Int128>)same, same);
        Console.WriteLine(overlap[0] == first && overlap[1] == secondReversed &&
            overlap[2] == thirdReversed && overlap[3] == thirdReversed);
    }

    public static void WideBitConverter()
    {
        var half = BitConverter.UInt16BitsToHalf(0xFE2A);
        var signed = new Int128(0x8123456789ABCDEFUL, 0x1020304050607080UL);
        var unsigned = new UInt128(0x0123456789ABCDEFUL, 0x1020304050607080UL);
        byte[] buffer = new byte[18];
        Console.WriteLine(BitConverter.TryWriteBytes(buffer.AsSpan(1, 1), half));
        Console.WriteLine(BitConverter.TryWriteBytes(buffer.AsSpan(1, 15), signed));
        Console.WriteLine(BitConverter.TryWriteBytes(buffer.AsSpan(1, 15), unsigned));
        Console.WriteLine(Convert.ToHexString(buffer));
        Console.WriteLine(BitConverter.TryWriteBytes(buffer.AsSpan(1, 2), half));
        Console.WriteLine(BitConverter.HalfToUInt16Bits(BitConverter.ToHalf(buffer.AsSpan(1, 2))));
        Console.WriteLine(BitConverter.HalfToUInt16Bits(BitConverter.ToHalf(buffer, 1)));
        Console.WriteLine(BitConverter.TryWriteBytes(buffer.AsSpan(1, 16), signed));
        Console.WriteLine(BitConverter.ToInt128(buffer.AsSpan(1, 16)) == signed);
        Console.WriteLine(BitConverter.ToInt128(buffer, 1) == signed);
        Console.WriteLine(BitConverter.TryWriteBytes(buffer.AsSpan(1, 16), unsigned));
        Console.WriteLine(BitConverter.ToUInt128(buffer.AsSpan(1, 16)) == unsigned);
        Console.WriteLine(BitConverter.ToUInt128(buffer, 1) == unsigned);
        Console.WriteLine(Convert.ToHexString(buffer));
        try { _ = BitConverter.ToHalf(buffer.AsSpan(1, 1)); }
        catch (ArgumentOutOfRangeException ex) { Console.WriteLine("short Half: " + ex.ParamName); }
        try { _ = BitConverter.ToInt128(buffer.AsSpan(1, 15)); }
        catch (ArgumentOutOfRangeException ex) { Console.WriteLine("short Int128: " + ex.ParamName); }
        try { _ = BitConverter.ToUInt128(buffer.AsSpan(1, 15)); }
        catch (ArgumentOutOfRangeException ex) { Console.WriteLine("short UInt128: " + ex.ParamName); }
    }

    private static bool GenericWriteBig<T>(T value, Span<byte> bytes, out int count) where T : IBinaryInteger<T> => value.TryWriteBigEndian(bytes, out count);
    private static bool GenericWriteLittle<T>(T value, Span<byte> bytes, out int count) where T : IBinaryInteger<T> => value.TryWriteLittleEndian(bytes, out count);
    private static bool GenericReadBig<T>(ReadOnlySpan<byte> bytes, bool unsigned, out T value) where T : IBinaryInteger<T> => T.TryReadBigEndian(bytes, unsigned, out value!);
    private static T GenericReadLittle<T>(ReadOnlySpan<byte> bytes, bool unsigned) where T : IBinaryInteger<T> => T.ReadLittleEndian(bytes, unsigned);
    private static int GenericByteCount<T>(T value) where T : IBinaryInteger<T> => value.GetByteCount();
    private static int GenericShortestBits<T>(T value) where T : IBinaryInteger<T> => value.GetShortestBitLength();
}
