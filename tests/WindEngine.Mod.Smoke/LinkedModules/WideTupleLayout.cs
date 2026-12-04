using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static class WideTupleLayout
{
    public static void Observe() => Measure(Console.Out);

    public static void Measure(TextWriter output)
    {
        var rows = new WideRow[2];
        ref var row = ref rows[0];
        row.Scale = BitConverter.UInt16BitsToHalf(0x7e21);
        row.Balance = new Int128(0x8011223344556677UL, 0x0807060504030201UL);
        ref byte origin = ref Unsafe.As<WideRow, byte>(ref row);
        int scale = Offset(ref origin, ref row.Scale);
        int balance = Offset(ref origin, ref row.Balance);
        var bytes = MemoryMarshal.AsBytes(rows.AsSpan());
        output.WriteLine(Unsafe.SizeOf<WideRow>());
        output.WriteLine(Offset(ref origin, ref rows[1]));
        output.WriteLine(scale);
        output.WriteLine(balance);
        output.WriteLine(Offset(ref origin, ref row.Tail));
        output.WriteLine((int)bytes[scale]);
        output.WriteLine((int)bytes[scale + 1]);
        output.WriteLine((int)bytes[balance]);
        output.WriteLine((int)bytes[balance + 15]);

        var tuples = new (byte Flags, nint Native, UInt128 Reward, byte Tail)[2];
        ref var tuple = ref tuples[0];
        ref byte start = ref Unsafe.As<(byte, nint, UInt128, byte), byte>(ref tuple);
        output.WriteLine(Offset(ref start, ref tuples[1]));
        output.WriteLine(Offset(ref start, ref tuple.Flags));
        output.WriteLine(Offset(ref start, ref tuple.Native));
        output.WriteLine(Offset(ref start, ref tuple.Reward));
        output.WriteLine(Offset(ref start, ref tuple.Tail));
    }

    private static int Offset<T>(ref byte first, ref T field) => (int)Unsafe.ByteOffset(ref first, ref Unsafe.As<T, byte>(ref field));

    [StructLayout(LayoutKind.Sequential)]
    private struct WideRow
    {
        public Half Scale;
        public Int128 Balance;
        public byte Tail;
    }
}
