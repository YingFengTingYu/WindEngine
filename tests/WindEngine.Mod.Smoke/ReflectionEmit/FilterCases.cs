using System.Reflection.Emit;

public static partial class ReflectionEmitCases
{
    public static bool Accept(Exception error, int value) =>
        error is InvalidOperationException && (value == 2 ? throw new ArithmeticException() : value == 1);

    public static void FilteredHandlers()
    {
        var method = new DynamicMethod("Filtered", typeof(int), [typeof(int)]);
        var il = method.GetILGenerator();
        var total = il.DeclareLocal(typeof(int));
        il.BeginExceptionBlock();
        il.Emit(OpCodes.Newobj, typeof(InvalidOperationException).GetConstructor(Type.EmptyTypes)!);
        il.Emit(OpCodes.Throw);
        il.BeginExceptFilterBlock();
        try
        {
            il.BeginCatchBlock(typeof(Exception));
            throw new InvalidOperationException("A filter accepted a typed handler.");
        }
        catch (ArgumentException) { }
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(ReflectionEmitCases).GetMethod(nameof(Accept))!);
        il.BeginCatchBlock(null);
        il.Emit(OpCodes.Pop);
        il.Emit(OpCodes.Ldc_I4, 20);
        il.Emit(OpCodes.Stloc, total);
        il.BeginCatchBlock(typeof(InvalidOperationException));
        il.Emit(OpCodes.Pop);
        il.Emit(OpCodes.Ldc_I4, 30);
        il.Emit(OpCodes.Stloc, total);
        il.BeginFinallyBlock();
        il.Emit(OpCodes.Ldloc, total);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Stloc, total);
        il.EndExceptionBlock();
        il.Emit(OpCodes.Ldloc, total);
        il.Emit(OpCodes.Ret);
        var run = method.CreateDelegate<Func<int, int>>();
        Console.WriteLine($"accepted={run(1)} rejected={run(0)} throwing={run(2)}");
        if (run(1) != 21 || run(0) != 31 || run(2) != 31) throw new InvalidOperationException();
    }
}
