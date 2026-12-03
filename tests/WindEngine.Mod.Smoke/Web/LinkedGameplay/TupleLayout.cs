using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static class TupleLayout
{
    public static void Observe() => Measure(Console.Out);

    public static unsafe void Measure(TextWriter output)
    {
        var aligned = new Aligned { Head = 0x04030201, Tuple = new(0x08070605), Tail = 0x0c0b0a09 };
        var packed = new Packed { Head = 0x11, Tuple = new(0x15141312), Tail = 0x1716 };
        output.WriteLine(IntPtr.Size);
        WriteBytes(output, (byte*)&aligned, sizeof(Aligned));
        WriteBytes(output, (byte*)&packed, sizeof(Packed));

        // Use the same tuple shape as the linked scoring module, with two rows to expose the stride.
        (byte Flags, long Points, byte Bonus)[] awards =
        [
            (0x29, 0x2827262524232221L, 0x2a),
            (0x39, 0x3837363534333231L, 0x3a)
        ];
        var bytes = MemoryMarshal.Cast<(byte Flags, long Points, byte Bonus), byte>(awards.AsSpan());
        output.WriteLine(Unsafe.SizeOf<(byte Flags, long Points, byte Bonus)>());
        output.WriteLine(bytes.Length);
        foreach (byte value in bytes)
        {
            output.WriteLine((int)value);
        }
    }

    private static unsafe void WriteBytes(TextWriter output, byte* bytes, int size)
    {
        output.WriteLine(size);
        for (int i = 0; i < size; i++)
        {
            output.WriteLine((int)bytes[i]);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Aligned
    {
        public uint Head;
        public ValueTuple<uint> Tuple;
        public uint Tail;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Packed
    {
        public byte Head;
        public ValueTuple<uint> Tuple;
        public ushort Tail;
    }
}
