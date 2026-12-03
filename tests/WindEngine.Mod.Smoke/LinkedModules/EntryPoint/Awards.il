.assembly extern mscorlib {}
.module Awards.netmodule

.class public auto ansi sealed Awards extends [mscorlib]System.Object
{
    .method public static void Play() cil managed
    {
        .entrypoint
        ldstr "reward:42"
        call void [mscorlib]System.Console::WriteLine(string)
        ret
    }
}
