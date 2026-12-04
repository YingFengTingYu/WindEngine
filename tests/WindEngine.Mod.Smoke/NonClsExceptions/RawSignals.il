.assembly extern mscorlib { .publickeytoken = (B7 7A 5C 56 19 34 E0 89) .ver 4:0:0:0 }
.assembly RawSignals {}
.module RawSignals.dll

.class public auto ansi abstract sealed RawSignals extends [mscorlib]System.Object
{
    .method public static void Raise(object payload) cil managed noinlining
    {
        ldarg.0
        throw
    }

    .method public static object CatchObject(class [mscorlib]System.Action run) cil managed noinlining
    {
        .locals init (object seen)
        .try {
            ldarg.0
            callvirt instance void [mscorlib]System.Action::Invoke()
            leave.s Done
        } catch [mscorlib]System.Object {
            stloc.0
            leave.s Done
        }
      Done:
        ldloc.0
        ret
    }

    .method public static void FilterAndRethrow(class [mscorlib]System.Action run,
        class [mscorlib]System.Func`2<object, bool> inspect) cil managed noinlining
    {
        .locals init (object seen)
        .try {
            ldarg.0
            callvirt instance void [mscorlib]System.Action::Invoke()
            leave.s Done
        } filter {
            stloc.0
            ldarg.1
            ldloc.0
            callvirt instance !1 class [mscorlib]System.Func`2<object, bool>::Invoke(!0)
            endfilter
        } {
            pop
            rethrow
        }
      Done:
        ret
    }

    .method public static string TypedCatch(object payload) cil managed noinlining
    {
        .locals init (string kind)
        .try {
            ldarg.0
            call void RawSignals::Raise(object)
            leave.s Done
        } catch [mscorlib]System.String {
            stloc.0
            leave.s Done
        } catch [mscorlib]System.Exception {
            pop
            ldstr "exception"
            stloc.0
            leave.s Done
        } catch [mscorlib]System.Object {
            pop
            ldstr "object"
            stloc.0
            leave.s Done
        }
      Done:
        ldloc.0
        ret
    }
}
