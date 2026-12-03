.assembly extern mscorlib { .publickeytoken = (B7 7A 5C 56 19 34 E0 89) .ver 4:0:0:0 }
.assembly GlobalMain { .hash algorithm 0x00008004 }
.module GlobalMain.dll
.module extern GlobalPart.netmodule
.file GlobalPart.netmodule .hash = (__PART_HASH__)
.file GlobalSibling.netmodule .hash = (__SIBLING_HASH__)

.field public static int32 Count
.method private static specialname rtspecialname void .cctor() cil managed
{
    ldc.i4.3
    stsfld int32 Count
    ret
}

.class public auto ansi abstract sealed Probe extends [mscorlib]System.Object
{
    .method public static void Execute() cil managed
    {
        .entrypoint
        ldsfld int32 Count
        call void [mscorlib]System.Console::WriteLine(int32)
        ldsfld int32 [.module GlobalPart.netmodule]::Count
        call void [mscorlib]System.Console::WriteLine(int32)
        ldc.i4.s 14
        stsfld int32 [.module GlobalPart.netmodule]::Count
        ldsfld int32 Count
        call void [mscorlib]System.Console::WriteLine(int32)
        ldc.i4.3
        call int32 [.module GlobalPart.netmodule]::Add(int32)
        call void [mscorlib]System.Console::WriteLine(int32)
        ldstr "linked"
        call int32 [.module GlobalPart.netmodule]::Add(string)
        call void [mscorlib]System.Console::WriteLine(int32)
        ldc.i4.7
        call !!0 [.module GlobalPart.netmodule]::Echo<int32>(!!0)
        call void [mscorlib]System.Console::WriteLine(int32)

        ldtoken method int32 [.module GlobalPart.netmodule]::Add(int32)
        call class [mscorlib]System.Reflection.MethodBase [mscorlib]System.Reflection.MethodBase::GetMethodFromHandle(valuetype [mscorlib]System.RuntimeMethodHandle)
        callvirt instance class [mscorlib]System.Reflection.Module [mscorlib]System.Reflection.MemberInfo::get_Module()
        callvirt instance string [mscorlib]System.Reflection.Module::get_Name()
        call void [mscorlib]System.Console::WriteLine(string)
        ldtoken field int32 [.module GlobalPart.netmodule]::Count
        call class [mscorlib]System.Reflection.FieldInfo [mscorlib]System.Reflection.FieldInfo::GetFieldFromHandle(valuetype [mscorlib]System.RuntimeFieldHandle)
        callvirt instance class [mscorlib]System.Reflection.Module [mscorlib]System.Reflection.MemberInfo::get_Module()
        callvirt instance string [mscorlib]System.Reflection.Module::get_Name()
        call void [mscorlib]System.Console::WriteLine(string)
        ret
    }
}
