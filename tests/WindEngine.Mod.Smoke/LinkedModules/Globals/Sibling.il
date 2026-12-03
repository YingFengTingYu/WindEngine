.module GlobalSibling.netmodule

.field public static int32 Count
.method private static specialname rtspecialname void .cctor() cil managed
{
    ldc.i4.s 10
    stsfld int32 Count
    ret
}

.method public static int32 Add(int32 amount) cil managed
{
    ldsfld int32 Count
    ldarg.0
    add
    ret
}
