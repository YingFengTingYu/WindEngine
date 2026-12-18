using WindEngine.Shaders.Compiler;
using static WindEngine.Shaders.Compiler.Gxm.GxpCompiler;

internal static class GxmEncodingTests
{
    public static void Instructions()
    {
        // Fixed words from the Vita3K shader logs for WIND00004 and FLIP00003.
        // Keep these independent of the field packing code in the compiler.
        var r0 = new PhysicalReg(Bank.Temp, 0);
        var r8 = new PhysicalReg(Bank.Temp, 8);
        var pa0 = new PhysicalReg(Bank.Primary, 0);
        var sa8 = new PhysicalReg(Bank.Secondary, 8);
        Check(0x08804080e0000000UL, Usse.Arithmetic(r0, 1, Alu.Mul, new(Bank.Secondary, 0), 0, pa0, 4));
        const int xyzw = 0 | 1 << 3 | 2 << 6 | 3 << 9;
        Check(0x08a4078530841108UL, Usse.Arithmetic(new(Bank.Output, 4), 15, Alu.Add, r8, xyzw, new(Bank.Secondary, 16), 0));
        Check(0x09800080f2009104UL, Usse.Arithmetic(new(Bank.Temp, 16), 1, Alu.Add, sa8, 1, sa8, 0, predicate: Predicate.P0));
        Check(0x4888868100038206UL, Usse.Test(r8, new(Bank.Temp, 12), Comparison.Less));
        Check(0x4888828130038404UL, Usse.Test(new(Bank.Temp, 16), sa8, Comparison.NotEqual));
        Check(0x30800008c0000202UL, Usse.Complex(ScalarOp.Reciprocal, r0, 2, sa8, 1));
        Check(0x30800208c0000202UL, Usse.Complex(ScalarOp.InverseSqrt, r0, 2, sa8, 1));
        Check(0x30800408c0000202UL, Usse.Complex(ScalarOp.Log2, r0, 2, sa8, 1));
        Check(0x30800608c0000202UL, Usse.Complex(ScalarOp.Exp2, r0, 2, sa8, 1));
        Check(0xe080c400c0800100UL, Usse.Sample(4, r0, 4));
        Check(0xe080c404c0808100UL, Usse.Sample(4, new(Bank.Primary, 4), 4));
        Reject(() => Usse.Sample(4, sa8, 4));
        Check(0x40840d7e0019840aUL, Usse.PackColor(pa0, r8));
        // VMOVC uses different bank bits for the predicate and each input.
        Check(0x38c04526a304108bUL, Usse.Conditional(new(Bank.Primary, 2), 3, new(Bank.Primary, 2),
            new(Bank.Primary, 4), new(Bank.Primary, 22), Comparison.Less));
        Reject(() => Usse.Conditional(r0, 7, pa0, r8, sa8, Comparison.Equal));
        Reject(() => Usse.Arithmetic(r0, 3, Alu.Dot, r8, xyzw, sa8, 4));
        Reject(() => Usse.Sample(0, new(Bank.Temp, 1), 4));
        Reject(() => Usse.Sample(128, r0, 4));
        Reject(() => Usse.PackColor(pa0, new(Bank.Secondary, 126)));
        Reject(() => Usse.Arithmetic(r0, 16, Alu.Add, r8, 0, sa8, 0));
        Reject(() => Usse.Arithmetic(r0, 1, Alu.Add, r8, 4096, sa8, 0));
        Reject(() => Usse.Complex(ScalarOp.Reciprocal, r0, 2, sa8, 4));
    }

    public static void Branches()
    {
        Check(0xf8000040000fffc4UL, Usse.Branch(-60, Predicate.Always));
        Check(0xfd00004000000002UL, Usse.Branch(2, Predicate.NotP0));
        Check(0xf900004000080000UL, Usse.Branch(-524288, Predicate.P0));
        Check(0xf80000400007ffffUL, Usse.Branch(524287, Predicate.Always));
        Reject(() => Usse.Branch(-524289, Predicate.Always));
        Reject(() => Usse.Branch(524288, Predicate.NotP0));
    }

    private static void Check(ulong expected, ulong actual)
    {
        if (expected != actual)
            throw new InvalidOperationException($"USSE expected {expected:x16}, got {actual:x16}.");
    }

    private static void Reject(Func<ulong> encode)
    {
        try { encode(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Invalid USSE encoding accepted.");
    }
}
