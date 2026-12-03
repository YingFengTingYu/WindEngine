.assembly extern mscorlib
{
    .publickeytoken = (B7 7A 5C 56 19 34 E0 89)
    .ver 4:0:0:0
}
.assembly BinderLookupGlobals {}
.module BinderLookupGlobals.dll

.class public auto ansi GlobalsMarker extends [mscorlib]System.Object
{
}

.method public static void Pick(int32 item) cil managed
{
    ret
}

.method public static void Pick(string item) cil managed
{
    ret
}

.method private static void Hidden() cil managed
{
    ret
}

.method public static void Wide(int32 item) cil managed
{
    ret
}

.method public static void Wide(int64 item) cil managed
{
    ret
}

.method public static void Wide(object item) cil managed
{
    ret
}

.method public static void Ambiguous(int32 first, int64 second) cil managed
{
    ret
}

.method public static void Ambiguous(int64 first, int32 second) cil managed
{
    ret
}
