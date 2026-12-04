using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;

public static partial class WideNumericProbe
{
    public static void BinarySpanEdges()
    {
        int[] numbers = { 0x01020304, 0x0a0b0c0d, 0x10111213, 0x20212223, 0x30313233 };
        BinaryPrimitives.ReverseEndianness(numbers.AsSpan(0, 3), numbers.AsSpan(1, 4));
        Console.WriteLine(numbers[1] == 0x04030201 && numbers[2] == 0x0d0c0b0a &&
            numbers[3] == 0x13121110 && numbers[4] == 0x30313233);
        BinaryPrimitives.ReverseEndianness(numbers.AsSpan(1, 3), numbers.AsSpan(0, 3));
        Console.WriteLine(numbers[0] == 0x01020304 && numbers[1] == 0x0a0b0c0d && numbers[2] == 0x10111213);

        byte[] bytes = new byte[25];
        bytes[0] = 0xff;
        Console.WriteLine(BitConverter.ToBoolean(bytes.AsSpan()));
        Console.WriteLine(BitConverter.TryWriteBytes(bytes.AsSpan(1, 2), '\u7389') &&
            BitConverter.ToChar(bytes.AsSpan(1)) == '\u7389');
        Console.WriteLine(BitConverter.TryWriteBytes(bytes.AsSpan(3, 0), true));
        Console.WriteLine(bytes[0] == 0xff && bytes[3] == 0);

        try { BinaryPrimitives.ReadInt64BigEndian(bytes.AsSpan(23)); }
        catch (ArgumentOutOfRangeException e) { Console.WriteLine(e.ParamName); }
        try { BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(23), -1); }
        catch (ArgumentOutOfRangeException e) { Console.WriteLine(e.ParamName); }
        try { BitConverter.ToInt64(bytes.AsSpan(23)); }
        catch (ArgumentOutOfRangeException e) { Console.WriteLine(e.ParamName); }
        try { BinaryPrimitives.ReverseEndianness(numbers.AsSpan(), numbers.AsSpan(1)); }
        catch (ArgumentException e) { Console.WriteLine(e.ParamName); }

        // Two 16-byte views of the same storage, offset by one byte.
        var source = MemoryMarshal.Cast<byte, long>(bytes.AsSpan(0, 16));
        var destination = MemoryMarshal.Cast<byte, long>(bytes.AsSpan(1, 16));
        try { BinaryPrimitives.ReverseEndianness(source, destination); }
        catch (ArgumentException e) { Console.WriteLine(e.ParamName is null && bytes[0] == 0xff); }

        byte[] hex = { 0x0a, 0x7b, 0xc2, 0xff };
        Console.WriteLine(Convert.ToHexString(hex));
        Console.WriteLine(Convert.ToHexStringLower(hex, 1, 2));
        Console.WriteLine(Convert.ToHexString(hex.AsSpan(1, 2)));
        Console.WriteLine(Convert.ToHexStringLower(hex.AsSpan(4)).Length);
        try { Convert.ToHexString(hex, 3, 2); }
        catch (ArgumentOutOfRangeException e) { Console.WriteLine(e.ParamName); }
        try { Convert.ToHexStringLower(hex, 1, -1); }
        catch (ArgumentOutOfRangeException e) { Console.WriteLine(e.ParamName); }
        try { Convert.ToHexString(null!, 0, 0); }
        catch (ArgumentNullException e) { Console.WriteLine(e.ParamName); }

        short[] words = [0, 0, 0];
        var bytesOfWords = MemoryMarshal.AsBytes(words.AsSpan(1));
        bytesOfWords[1] = 0x12;
        bytesOfWords[0] = 0x34;
        ReadOnlySpan<short> readOnlyWords = words;
        Console.WriteLine(bytesOfWords.Length == 4 && words[0] == 0 && words[1] == 0x1234);
        Console.WriteLine(MemoryMarshal.AsBytes(readOnlyWords)[3] == 0x12);
        try { _ = MemoryMarshal.AsBytes(default(Span<ValueTuple<object>>)).Length; }
        catch (ArgumentException) { Console.WriteLine("contains references"); }
    }
}
