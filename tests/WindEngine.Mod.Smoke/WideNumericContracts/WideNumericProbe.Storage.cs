using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static partial class WideNumericProbe
{
    public static void WideBoxing()
    {
        var signed = new Int128(1, 0x100000001UL);
        var unsigned = new UInt128(2, 0x200000002UL);
        var half = BitConverter.UInt16BitsToHalf(0x8000);
        object boxedSigned = signed;
        object boxedUnsigned = unsigned;
        object boxedHalf = half;
        signed = Int128.Zero;
        unsigned = UInt128.Zero;
        half = (Half)1;
        Console.WriteLine(boxedSigned.GetType() == typeof(Int128) && (Int128)boxedSigned != signed);
        Console.WriteLine(boxedUnsigned.GetType() == typeof(UInt128) && (UInt128)boxedUnsigned != unsigned);
        Console.WriteLine(boxedHalf.GetType() == typeof(Half) && (Half)boxedHalf != half);
        Console.WriteLine(typeof(INumber<Int128>).IsInstanceOfType(boxedSigned));
        Console.WriteLine(typeof(IBinaryInteger<UInt128>).IsAssignableFrom(typeof(UInt128)));
        Console.WriteLine(typeof(IFloatingPointIeee754<Half>).IsAssignableFrom(typeof(Half)));
        Console.WriteLine(BitConverter.HalfToUInt16Bits((Half)boxedHalf));
        Console.WriteLine(((IComparable<Int128>)boxedSigned).CompareTo(Int128.Zero));
        Console.WriteLine(((IEquatable<UInt128>)boxedUnsigned).Equals(new UInt128(2, 0x200000002UL)));
        Console.WriteLine(((IEquatable<Half>)boxedHalf).Equals((Half)0));
        Unsafe.Unbox<Int128>(boxedSigned) = Int128.MinValue;
        Console.WriteLine((Int128)boxedSigned == Int128.MinValue);
        Console.WriteLine(signed == Int128.Zero);
    }

    public static void WideReflection()
    {
        var unsignedType = typeof(UInt128);
        var constructor = unsignedType.GetConstructor(new Type[] { typeof(ulong), typeof(ulong) })!;
        var unsigned = (UInt128)constructor.Invoke(new object[] { 2UL, 3UL });
        Console.WriteLine(unsigned.ToString(Invariant));
        var parse = typeof(Int128).GetMethod("Parse", new Type[] { typeof(string), typeof(IFormatProvider) })!;
        var signed = (Int128)parse.Invoke(null, new object[] { "-18446744073709551617", Invariant })!;
        Console.WriteLine(signed.ToString(Invariant));
        var field = typeof(ValueTuple<byte, Int128>).GetField("Item2")!;
        object row = new ValueTuple<byte, Int128>(7, Int128.Zero);
        field.SetValue(row, signed);
        Console.WriteLine(field.FieldType == typeof(Int128));
        Console.WriteLine((Int128)field.GetValue(row)! == signed);
        Console.WriteLine(((ValueTuple<byte, Int128>)row).Item1);
        Console.WriteLine(((ValueTuple<byte, Int128>)row).Item2 == signed);
    }

    public static void WideInterfaceMap()
    {
        var target = typeof(UInt128);
        var type = typeof(IAdditionOperators<UInt128, UInt128, UInt128>);
        var mapping = target.GetInterfaceMap(type);
        for (int i = 0; i < mapping.InterfaceMethods.Length; i++)
        {
            if (mapping.InterfaceMethods[i].Name != "op_Addition") continue;
            var method = mapping.TargetMethods[i];
            Console.WriteLine(method.IsStatic && method.ReturnType == target && method.DeclaringType == target);
            object[] args = { new UInt128(1, ulong.MaxValue), UInt128.One };
            Console.WriteLine(((UInt128)method.Invoke(null, args)!).ToString(Invariant));
            return;
        }
        throw new MissingMethodException("The UInt128 addition interface slot has no target.");
    }

    public static void WideArrays()
    {
        var signed = new Int128(1, 17);
        Array reflected = Array.CreateInstance(typeof(Int128), 3);
        reflected.SetValue(signed, 1);
        Console.WriteLine(reflected.GetType() == typeof(Int128[]));
        Console.WriteLine((Int128)reflected.GetValue(0)! == Int128.Zero);
        Console.WriteLine((Int128)reflected.GetValue(1)! == signed);
        var source = (Int128[])reflected;
        var copy = new Int128[4];
        Array.Copy(source, 1, copy, 2, 2);
        source[1] = Int128.MinValue;
        Console.WriteLine(copy[2] == signed && copy[3] == Int128.Zero);
        UInt128[] initialized = [new UInt128(1, 0), new UInt128(2, 3)];
        Console.WriteLine(initialized[0] != initialized[1]);
        Console.WriteLine(initialized[1].ToString(Invariant));
        Half[] empty = new Half[1];
        Console.WriteLine(BitConverter.HalfToUInt16Bits(empty[0]));
    }

    public static void WideHalfSpan()
    {
        Half[] halves = [BitConverter.UInt16BitsToHalf(0xFE2A), BitConverter.UInt16BitsToHalf(0x8000)];
        var words = MemoryMarshal.Cast<Half, ushort>(halves.AsSpan());
        Console.WriteLine(Unsafe.SizeOf<Half>());
        Console.WriteLine(words.Length);
        Console.WriteLine(words[0]);
        Console.WriteLine(words[1]);
        words[0] = 1;
        Console.WriteLine(Half.IsSubnormal(halves[0]));
        halves[1] = (Half)1;
        Console.WriteLine(words[1]);
        var bytes = MemoryMarshal.Cast<Half, byte>((ReadOnlySpan<Half>)halves.AsSpan());
        Console.WriteLine(bytes[3]);
    }

    public static void WideSpan()
    {
        Int128[] values = [new Int128(0x8123456789ABCDEFUL, 0x1020304050607080UL), Int128.One];
        var words = MemoryMarshal.Cast<Int128, ulong>(values.AsSpan());
        Console.WriteLine(Unsafe.SizeOf<Int128>());
        Console.WriteLine(Unsafe.SizeOf<UInt128>());
        Console.WriteLine(words.Length);
        Console.WriteLine(words[0]);
        Console.WriteLine(words[1]);
        words[2] = 12;
        Console.WriteLine(values[1] == (Int128)12);
        var unsigned = MemoryMarshal.Cast<Int128, UInt128>(values.AsSpan());
        Console.WriteLine(unsigned[0] == new UInt128(0x8123456789ABCDEFUL, 0x1020304050607080UL));
        unsigned[0] = UInt128.MaxValue;
        Console.WriteLine(values[0] == Int128.NegativeOne);
        Console.WriteLine(words[0] == ulong.MaxValue && words[1] == ulong.MaxValue);
        var bytes = MemoryMarshal.Cast<ulong, byte>(words);
        var shifted = MemoryMarshal.Cast<byte, UInt128>(bytes.Slice(9));
        shifted[0] = new UInt128(0, 0);
        Console.WriteLine(bytes[8]);
        Console.WriteLine(bytes[9]);
        Console.WriteLine(bytes[24]);
        Console.WriteLine(bytes[25]);
    }

    public static void WideStructLayout()
    {
        var rows = new WideSequential[2];
        rows[0].Start = 0x61;
        rows[0].Value = new Int128(0x8123456789ABCDEFUL, 0x1020304050607080UL);
        rows[0].End = 0x62;
        var bytes = MemoryMarshal.Cast<WideSequential, byte>(rows.AsSpan());
        ref byte first = ref FirstByte(ref rows[0]);
        int valueOffset = Offset(ref first, ref rows[0].Value);
        Console.WriteLine(Unsafe.SizeOf<WideSequential>());
        Console.WriteLine(Offset(ref first, ref rows[1]));
        Console.WriteLine(Offset(ref first, ref rows[0].Start));
        Console.WriteLine(valueOffset);
        Console.WriteLine(Offset(ref first, ref rows[0].End));
        Console.WriteLine(Marshal.SizeOf<WideSequential>());
        Console.WriteLine((int)Marshal.OffsetOf<WideSequential>(nameof(WideSequential.Value)));
        Console.WriteLine(bytes[valueOffset]);
        Console.WriteLine(bytes[valueOffset + 15]);
        bytes[valueOffset] = 0x42;
        Console.WriteLine(rows[0].Value == new Int128(0x8123456789ABCDEFUL, 0x1020304050607042UL));
        Console.WriteLine(rows[0].Start == 0x61 && rows[0].End == 0x62 && rows[1].Value == Int128.Zero);
    }

    public static void WideTupleLayout()
    {
        (byte, Int128, Half, byte, UInt128)[] rows = new (byte, Int128, Half, byte, UInt128)[2];
        rows[0] = (0x59, new Int128(1, 0x54), BitConverter.UInt16BitsToHalf(0x8000), 0x43, new UInt128(2, 0x48));
        var bytes = MemoryMarshal.Cast<(byte, Int128, Half, byte, UInt128), byte>(rows.AsSpan());
        ref var row = ref rows[0];
        ref byte first = ref FirstByte(ref row);
        Console.WriteLine(Unsafe.SizeOf<(byte, Int128, Half, byte, UInt128)>());
        Console.WriteLine(Offset(ref first, ref rows[1]));
        Console.WriteLine(Offset(ref first, ref row.Item1));
        int signedOffset = Offset(ref first, ref row.Item2);
        int halfOffset = Offset(ref first, ref row.Item3);
        Console.WriteLine(signedOffset);
        Console.WriteLine(halfOffset);
        Console.WriteLine(Offset(ref first, ref row.Item4));
        int unsignedOffset = Offset(ref first, ref row.Item5);
        Console.WriteLine(unsignedOffset);
        Console.WriteLine(bytes[signedOffset] == 0x54 && bytes[halfOffset + 1] == 0x80 && bytes[unsignedOffset] == 0x48);
        Console.WriteLine(Unsafe.AreSame(ref FirstByte(ref row.Item2), ref bytes[signedOffset]));
        bytes[signedOffset + 8] = 0x18;
        bytes[halfOffset + 1] = 0x3C;
        row.Item5 = new UInt128(3, 0x57);
        Console.WriteLine(row.Item2 == new Int128(0x18, 0x54) && row.Item3 == (Half)1 && bytes[unsignedOffset] == 0x57);
        Console.WriteLine(row.Item1 == 0x59 && row.Item4 == 0x43 && rows[1].Item2 == Int128.Zero);
    }

    public static void WideNativeLayout()
    {
        (byte, nint, Int128, nuint, byte)[] rows = new (byte, nint, Int128, nuint, byte)[2];
        ref var row = ref rows[0];
        ref byte first = ref FirstByte(ref row);
        Console.WriteLine(IntPtr.Size);
        Console.WriteLine(Unsafe.SizeOf<(byte, nint, Int128, nuint, byte)>());
        Console.WriteLine(Offset(ref first, ref rows[1]));
        Console.WriteLine(Offset(ref first, ref row.Item1));
        Console.WriteLine(Offset(ref first, ref row.Item2));
        Console.WriteLine(Offset(ref first, ref row.Item3));
        Console.WriteLine(Offset(ref first, ref row.Item4));
        Console.WriteLine(Offset(ref first, ref row.Item5));
    }

    private static ref byte FirstByte<T>(ref T value) => ref Unsafe.As<T, byte>(ref value);
    private static int Offset<T>(ref byte first, ref T field) => (int)Unsafe.ByteOffset(ref first, ref FirstByte(ref field));

    [StructLayout(LayoutKind.Sequential)]
    private struct WideSequential
    {
        public byte Start;
        public Int128 Value;
        public byte End;
    }
}
