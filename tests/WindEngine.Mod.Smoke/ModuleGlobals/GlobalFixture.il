.assembly extern mscorlib
{
    .publickeytoken = (B7 7A 5C 56 19 34 E0 89)
    .ver 4:0:0:0
}
.assembly GlobalFixture {}
.module GlobalFixture.dll

.field public static int32 Count
.field assembly static int32 InternalCount
.field private static int32 Secret
.field public static literal int32 Limit = int32(19)
.data CounterBytes = int32(23)
.data ReadOnlyBytes = int32(29)
.field public static int32 Counter at CounterBytes
.field public static initonly int32 ReadOnlyCounter at ReadOnlyBytes

.method private static specialname rtspecialname void .cctor() cil managed
{
    .maxstack 1
    ldc.i4.s 11
    stsfld int32 Count
    ret
}

.method public static int32 Add(int32 amount) cil managed
{
    .maxstack 2
    ldsfld int32 Count
    ldarg.0
    add
    ret
}

.method public static int32 Add(string amount) cil managed
{
    .maxstack 1
    ldarg.0
    call instance int32 [mscorlib]System.String::get_Length()
    ret
}

.method public static int64 Wide(int64 amount) cil managed
{
    ldarg.0
    ret
}

.method public static float64 Wide(float64 amount) cil managed
{
    ldarg.0
    ret
}

.method public static object AsObject(object item) cil managed
{
    ldarg.0
    ret
}

.method public static int32 Echo(int32 amount) cil managed
{
    ldarg.0
    ret
}

.method public static int32 ECHO(int32 amount) cil managed
{
    ldarg.0
    ret
}

.method public static vararg int32 Variable(int32 amount) cil managed
{
    ldarg.0
    ret
}

.method assembly static int32 InternalMethod() cil managed
{
    ldsfld int32 InternalCount
    ret
}

.method private static int32 HiddenMethod() cil managed
{
    ldsfld int32 Secret
    ret
}

.method private static int32 Restricted() cil managed
{
    call int32 [mscorlib]System.Environment::get_ProcessorCount()
    ret
}

.method public static int32 ReadRva() cil managed
{
    ldsfld int32 Counter
    ret
}

.method public static void WriteRva(int32 replacement) cil managed
{
    ldarg.0
    stsfld int32 Counter
    ret
}

.method public static int32 ReadRvaAddress() cil managed
{
    ldsflda int32 Counter
    ldind.i4
    ret
}

.method public static void WriteRvaAddress(int32 replacement) cil managed
{
    ldsflda int32 Counter
    ldarg.0
    stind.i4
    ret
}

.method public static int32 ReadRvaArray() cil managed
{
    .maxstack 3
    ldc.i4.1
    newarr [mscorlib]System.Int32
    dup
    ldtoken field int32 Counter
    call void [mscorlib]System.Runtime.CompilerServices.RuntimeHelpers::InitializeArray(class [mscorlib]System.Array, valuetype [mscorlib]System.RuntimeFieldHandle)
    ldc.i4.0
    ldelem.i4
    ret
}

.class public auto ansi abstract sealed Marker extends [mscorlib]System.Object
{
    .field public static int32 Count
    .method public static int32 TypeOnly() cil managed
    {
        ldc.i4.5
        ret
    }
}
