.assembly extern mscorlib { .publickeytoken = (B7 7A 5C 56 19 34 E0 89) .ver 4:0:0:0 }
.module GlobalPart.netmodule
.module extern GlobalSibling.netmodule

.field public static int32 Count
.method private static specialname rtspecialname void .cctor() cil managed
{
    ldsflda int32 [.module GlobalSibling.netmodule]::Count
    ldind.i4
    ldc.i4.1
    add
    stsfld int32 Count
    ret
}

.method public static int32 Add(int32 amount) cil managed
{
    ldsfld int32 Count
    ldarg.0
    call int32 [.module GlobalSibling.netmodule]::Add(int32)
    add
    ret
}

.method public static int32 Add(string amount) cil managed
{
    ldarg.0
    callvirt instance int32 [mscorlib]System.String::get_Length()
    ret
}

.method public static !!T Echo<T>(!!T item) cil managed
{
    ldarg.0
    ret
}
