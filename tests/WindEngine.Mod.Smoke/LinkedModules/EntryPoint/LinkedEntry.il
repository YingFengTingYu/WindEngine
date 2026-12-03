.assembly extern mscorlib {}
.assembly LinkedEntry {}
.module LinkedEntry.exe

.file Awards.netmodule .entrypoint
.class extern public Awards { .file Awards.netmodule .class 0x02000002 }

.class public auto ansi sealed Inspect extends [mscorlib]System.Object
{
    .method public static void Check() cil managed
    {
        .maxstack 3
        call class [mscorlib]System.Reflection.Assembly [mscorlib]System.Reflection.Assembly::GetExecutingAssembly()
        callvirt instance class [mscorlib]System.Reflection.MethodInfo [mscorlib]System.Reflection.Assembly::get_EntryPoint()
        dup
        callvirt instance string [mscorlib]System.Reflection.MemberInfo::get_Name()
        call void [mscorlib]System.Console::WriteLine(string)
        dup
        callvirt instance class [mscorlib]System.Reflection.Module [mscorlib]System.Reflection.MemberInfo::get_Module()
        callvirt instance string [mscorlib]System.Reflection.Module::get_ScopeName()
        call void [mscorlib]System.Console::WriteLine(string)
        ldnull
        ldnull
        callvirt instance object [mscorlib]System.Reflection.MethodBase::Invoke(object, object[])
        pop
        ret
    }
}
