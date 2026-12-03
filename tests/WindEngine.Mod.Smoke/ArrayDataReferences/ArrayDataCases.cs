using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static class ArrayDataCases
{
    private struct Reward { public int Value; public string Name; }
    [StructLayout(LayoutKind.Auto)]
    private struct AutoReward { public int Value; }

    public static void Typed()
    {
        int[] scores = [13, 21, 34];
        ref int first = ref MemoryMarshal.GetArrayDataReference(scores);
        Require(Unsafe.AreSame(ref scores[0], ref first));
        ref int last = ref Unsafe.Add(ref first, 2);
        last += first;
        Require(Unsafe.AreSame(ref last, ref scores[2]) && scores[2] == 47);
        Require(Unsafe.AreSame(ref Unsafe.Add(ref last, -2), ref first));
        Console.WriteLine(scores[2]);
    }

    public static void ReferenceSlots()
    {
        string[] labels = ["one", "two"];
        object[] covariant = labels;
        ref object first = ref MemoryMarshal.GetArrayDataReference(covariant);
        Unsafe.Add(ref first, 1) = "three";
        ref byte raw = ref MemoryMarshal.GetArrayDataReference((Array)labels);
        ref string label = ref Unsafe.As<byte, string>(ref raw);
        Require(Unsafe.AreSame(ref label, ref labels[0]));
        label = "new";
        Require(labels[0] == "new" && labels[1] == "three");
        Console.WriteLine(labels[0]);
    }

    public static void ValueWithReference()
    {
        Reward[] rows = new Reward[2];
        ref byte raw = ref MemoryMarshal.GetArrayDataReference((Array)rows);
        ref Reward last = ref Unsafe.Add(ref Unsafe.As<byte, Reward>(ref raw), 1);
        last = new Reward { Value = 31, Name = "coin" };
        Require(Unsafe.AreSame(ref last, ref rows[1]));
        Require(rows[1].Value == 31 && rows[1].Name == "coin");
        rows[1].Value++;
        Console.WriteLine(last.Value);
    }

    public static void AutoLayoutSlot()
    {
        var rewards = new AutoReward[2];
        ref byte raw = ref MemoryMarshal.GetArrayDataReference((Array)rewards);
        ref AutoReward first = ref Unsafe.As<byte, AutoReward>(ref raw);
        ref AutoReward other = ref Unsafe.Add(ref first, 1);
        other.Value = 59;
        Require(Unsafe.AreSame(ref other, ref rewards[1]));
        Console.WriteLine(rewards[1].Value);
    }

    public static void SameCastAddress()
    {
        int[] values = [9, 8, 7];
        Span<byte> bytes = MemoryMarshal.Cast<int, byte>(values.AsSpan(1));
        ref byte data = ref MemoryMarshal.GetArrayDataReference((Array)values);
        Require(Unsafe.AreSame(ref bytes[0], ref Unsafe.Add(ref data, sizeof(int))));
        Require(Unsafe.AreSame(ref bytes[1], ref Unsafe.Add(ref data, sizeof(int) + 1)));
        Console.WriteLine(bytes[0]);
    }

    public static void Rectangular()
    {
        var map = new int[2, 3];
        ref byte raw = ref MemoryMarshal.GetArrayDataReference((Array)map);
        ref int first = ref Unsafe.As<byte, int>(ref raw);
        ref int cell = ref Unsafe.Add(ref first, 4);
        cell = 198;
        Require(Unsafe.AreSame(ref cell, ref map[1, 1]) && map[1, 1] == 198);
        map[1, 1]++;
        Console.WriteLine(cell);
    }

    public static void LowerBound()
    {
        Array levels = Array.CreateInstance(typeof(int), new[] { 2, 3 }, new[] { -3, 7 });
        levels.SetValue(28, -3, 7);
        ref byte raw = ref MemoryMarshal.GetArrayDataReference(levels);
        ref int first = ref Unsafe.As<byte, int>(ref raw);
        Require(first == 28);
        Unsafe.Add(ref first, 4) = 47;
        Console.WriteLine((int)levels.GetValue(-2, 8)!);
    }

    public static void Unaligned()
    {
        ushort[] values = [0, 0];
        ref byte first = ref MemoryMarshal.GetArrayDataReference((Array)values);
        ref byte secondByte = ref Unsafe.Add(ref first, 1);
        Unsafe.As<byte, ushort>(ref secondByte) = 0x1234;
        Require(Unsafe.Add(ref first, 2) == 0x12);
        Console.WriteLine(values[0]);
        Console.WriteLine(values[1]);
    }

    public static void EmptyAndNull()
    {
        int[] a = new int[0];
        int[] b = new int[0];
        ref int first = ref MemoryMarshal.GetArrayDataReference(a);
        Require(Unsafe.AreSame(ref first, ref MemoryMarshal.GetArrayDataReference(a)));
        Require(!Unsafe.AreSame(ref first, ref MemoryMarshal.GetArrayDataReference(b)));
        ref byte raw = ref MemoryMarshal.GetArrayDataReference((Array)a);
        Require(Unsafe.AreSame(ref first, ref Unsafe.As<byte, int>(ref raw)));
        int exceptions = 0;
        try { _ = MemoryMarshal.GetArrayDataReference<int>(null!); } catch (NullReferenceException) { exceptions++; }
        try { _ = MemoryMarshal.GetArrayDataReference((Array)null!); } catch (NullReferenceException) { exceptions++; }
        Require(exceptions == 2);
        Console.WriteLine(exceptions);
    }

    private static void Require(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Unexpected array data reference.");
    }

    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(Typed): Typed(); break;
            case nameof(ReferenceSlots): ReferenceSlots(); break;
            case nameof(ValueWithReference): ValueWithReference(); break;
            case nameof(AutoLayoutSlot): AutoLayoutSlot(); break;
            case nameof(SameCastAddress): SameCastAddress(); break;
            case nameof(Rectangular): Rectangular(); break;
            case nameof(LowerBound): LowerBound(); break;
            case nameof(Unaligned): Unaligned(); break;
            case nameof(EmptyAndNull): EmptyAndNull(); break;
            default: throw new ArgumentException(args[0]);
        }
    }
}
