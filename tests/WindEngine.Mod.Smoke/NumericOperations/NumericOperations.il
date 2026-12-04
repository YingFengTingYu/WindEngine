.assembly extern mscorlib { .publickeytoken = (B7 7A 5C 56 19 34 E0 89) .ver 4:0:0:0 }
.assembly NumericOperations {}
.module NumericOperations.dll

.class public auto ansi abstract sealed NumericOperations extends [mscorlib]System.Object
{
    .method public static void Main(string[] args) cil managed
    {
        .entrypoint
        ldarg.0
        ldc.i4.0
        ldelem.ref
        dup
        ldstr "MixedComparisons"
        call bool [mscorlib]System.String::op_Equality(string, string)
        brfalse.s Arithmetic
        pop
        call void NumericOperations::MixedComparisons()
        ret
      Arithmetic:
        ldstr "MixedArithmetic"
        call bool [mscorlib]System.String::op_Equality(string, string)
        brfalse.s Floating
        call void NumericOperations::MixedArithmetic()
        ret
      Floating:
        call void NumericOperations::Unordered()
        ret
    }

    .method private static int32 CompareGreater(int32 small, native int large) cil managed noinlining
    {
        ldarg.0
        ldarg.1
        cgt.un
        ret
    }

    .method private static int32 CompareLess(native int large, int32 small) cil managed noinlining
    {
        ldarg.0
        ldarg.1
        clt.un
        ret
    }

    .method private static int32 BranchGreater(int32 small, native int large) cil managed noinlining
    {
        ldarg.0
        ldarg.1
        bgt.un.s Taken
        ldc.i4.0
        ret
      Taken:
        ldc.i4.1
        ret
    }

    .method private static int32 BranchLess(native int large, int32 small) cil managed noinlining
    {
        ldarg.0
        ldarg.1
        blt.un Taken
        ldc.i4.0
        ret
      Taken:
        ldc.i4.1
        ret
    }

    .method public static void MixedComparisons() cil managed
    {
        .locals init ([0] native int wide)
        ldc.i8 0x100000000
        conv.i
        stloc.0

        ldc.i4.m1
        ldloc.0
        call int32 NumericOperations::CompareGreater(int32, native int)
        call void [mscorlib]System.Console::WriteLine(int32)
        ldloc.0
        ldc.i4.m1
        call int32 NumericOperations::CompareLess(native int, int32)
        call void [mscorlib]System.Console::WriteLine(int32)
        ldc.i4.m1
        ldloc.0
        call int32 NumericOperations::BranchGreater(int32, native int)
        call void [mscorlib]System.Console::WriteLine(int32)
        ldloc.0
        ldc.i4.m1
        call int32 NumericOperations::BranchLess(native int, int32)
        call void [mscorlib]System.Console::WriteLine(int32)
        ret
    }

    .method private static native int Add(int32 small, native int large) cil managed noinlining
    {
        ldarg.0
        ldarg.1
        add.ovf.un
        ret
    }

    .method private static native int Subtract(native int large, int32 small) cil managed noinlining
    {
        ldarg.0
        ldarg.1
        sub.ovf.un
        ret
    }

    .method private static native int Multiply(int32 small, native int large) cil managed noinlining
    {
        ldarg.0
        ldarg.1
        mul.ovf.un
        ret
    }

    .method private static native int Divide(int32 small, native int large) cil managed noinlining
    {
        ldarg.0
        ldarg.1
        div.un
        ret
    }

    .method private static native int Remainder(native int large, int32 small) cil managed noinlining
    {
        ldarg.0
        ldarg.1
        rem.un
        ret
    }

    .method public static void MixedArithmetic() cil managed
    {
        ldc.i4.m1
        ldc.i4.0
        conv.i
        call native int NumericOperations::Add(int32, native int)
        conv.u8
        call void [mscorlib]System.Console::WriteLine(uint64)

        .try
        {
            ldc.i4.m1
            conv.u
            ldc.i4.m1
            call native int NumericOperations::Subtract(native int, int32)
            conv.u8
            call void [mscorlib]System.Console::WriteLine(uint64)
            leave.s AfterSubtract
        }
        catch [mscorlib]System.OverflowException
        {
            pop
            ldstr "overflow"
            call void [mscorlib]System.Console::WriteLine(string)
            leave.s AfterSubtract
        }
      AfterSubtract:
        ldc.i4.m1
        ldc.i4.1
        conv.i
        call native int NumericOperations::Multiply(int32, native int)
        conv.u8
        call void [mscorlib]System.Console::WriteLine(uint64)

        ldc.i4.m1
        ldc.i4.3
        conv.i
        call native int NumericOperations::Divide(int32, native int)
        conv.u8
        call void [mscorlib]System.Console::WriteLine(uint64)

        ldc.i4.m1
        conv.u
        ldc.i4.s -2
        call native int NumericOperations::Remainder(native int, int32)
        conv.u8
        call void [mscorlib]System.Console::WriteLine(uint64)
        ret
    }

    .method private static int32 CompareNaN(float32 a, float32 b) cil managed noinlining
    {
        ldarg.0
        ldarg.1
        ceq
        ldarg.0
        ldarg.1
        cgt
        add
        ldarg.0
        ldarg.1
        clt
        add
        ldarg.0
        ldarg.1
        cgt.un
        ldc.i4.1
        shl
        or
        ldarg.0
        ldarg.1
        clt.un
        ldc.i4.2
        shl
        or
        ret
    }

    .method private static int32 BranchNaN(float64 a, float64 b) cil managed noinlining
    {
        ldarg.0
        ldarg.1
        beq.s Unexpected
        ldarg.0
        ldarg.1
        bge.s Unexpected
        ldarg.0
        ldarg.1
        bgt Unexpected
        ldarg.0
        ldarg.1
        ble.s Unexpected
        ldarg.0
        ldarg.1
        blt Unexpected
        ldarg.0
        ldarg.1
        bne.un.s NotEqual
      Unexpected:
        ldc.i4.0
        ret
      NotEqual:
        ldarg.0
        ldarg.1
        bge.un GreaterOrEqual
        br.s Unexpected
      GreaterOrEqual:
        ldarg.0
        ldarg.1
        bgt.un.s Greater
        br.s Unexpected
      Greater:
        ldarg.0
        ldarg.1
        ble.un.s LessOrEqual
        br.s Unexpected
      LessOrEqual:
        ldarg.0
        ldarg.1
        blt.un Less
        br.s Unexpected
      Less:
        ldc.i4.1
        ret
    }

    .method public static void Unordered() cil managed
    {
        ldc.r4 float32(0x7FC00000)
        ldc.r4 1.0
        call int32 NumericOperations::CompareNaN(float32, float32)
        call void [mscorlib]System.Console::WriteLine(int32)
        ldc.r4 1.0
        ldc.r4 float32(0x7FC00000)
        call int32 NumericOperations::CompareNaN(float32, float32)
        call void [mscorlib]System.Console::WriteLine(int32)
        ldc.r8 float64(0x7FF8000000000000)
        ldc.r8 1.0
        call int32 NumericOperations::BranchNaN(float64, float64)
        call void [mscorlib]System.Console::WriteLine(int32)
        ldc.r8 1.0
        ldc.r8 float64(0x7FF8000000000000)
        call int32 NumericOperations::BranchNaN(float64, float64)
        call void [mscorlib]System.Console::WriteLine(int32)
        ret
    }
}
