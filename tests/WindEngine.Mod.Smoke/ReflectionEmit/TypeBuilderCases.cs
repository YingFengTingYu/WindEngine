using System.Reflection;
using System.Reflection.Emit;

public static partial class ReflectionEmitCases
{
    public static void TypeBuilderBasics()
    {
        ModuleBuilder module = CreateEmitModule("RoundScores");
        TypeBuilder builder = module.DefineType("Game.RoundScore", TypeAttributes.Public | TypeAttributes.Sealed);
        FieldBuilder total = builder.DefineField("total", typeof(int), FieldAttributes.Private);
        var constructor = builder.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(int)]);
        var il = constructor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes)!);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Stfld, total);
        il.Emit(OpCodes.Ret);

        var award = builder.DefineMethod("Award", MethodAttributes.Public, typeof(int), [typeof(int)]);
        il = award.GetILGenerator();
        Label readTotal = il.DefineLabel();
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ble_S, readTotal);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Ldfld, total);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Stfld, total);
        il.MarkLabel(readTotal);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, total);
        il.Emit(OpCodes.Ret);

        if (builder.IsCreated()) throw new InvalidOperationException("The type was already created.");
        Type type = builder.CreateType()!;
        if (!builder.IsCreated() || !ReferenceEquals(type, builder.CreateType()))
            throw new InvalidOperationException("CreateType returned a different type on its second call.");
        Console.WriteLine($"created={type.FullName}");

        var reflectedConstructor = type.GetConstructor([typeof(int)])!;
        var reflectedAward = type.GetMethod("Award")!;
        var reflectedTotal = type.GetField("total", BindingFlags.Instance | BindingFlags.NonPublic)!;
        object player = reflectedConstructor.Invoke([40]);
        object other = reflectedConstructor.Invoke([90]);
        if (player.GetType() != type || (int)reflectedTotal.GetValue(player)! != 40)
            throw new InvalidOperationException("The reflected constructor did not initialize the emitted field.");
        int first = (int)reflectedAward.Invoke(player, [12])!;
        int rejected = (int)reflectedAward.Invoke(player, [-10])!;
        int next = (int)reflectedAward.Invoke(player, [5])!;
        int otherTotal = (int)reflectedTotal.GetValue(other)!;
        if (first != 52 || rejected != 52 || next != 57 || (int)reflectedTotal.GetValue(player)! != next || otherTotal != 90)
            throw new InvalidOperationException("The emitted method or instance fields produced an unexpected score.");
        Console.WriteLine($"scores={first}/{rejected}/{next} other={otherTotal}");

        ExpectClosedType(() => builder.DefineField("lateField", typeof(int), FieldAttributes.Public));
        ExpectClosedType(() => builder.DefineMethod("LateMethod", MethodAttributes.Public, typeof(void), Type.EmptyTypes));
        ExpectClosedType(() => builder.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, Type.EmptyTypes));
        Console.WriteLine("late definitions rejected");
    }

    public static void TypeBuilderInstructionBudget()
    {
        ModuleBuilder module = CreateEmitModule("InstructionCounter");
        TypeBuilder builder = module.DefineType("Game.EmitInstructionCounter", TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Abstract);
        MethodBuilder method = builder.DefineMethod("CountTo", MethodAttributes.Public | MethodAttributes.Static, typeof(int), [typeof(int)]);
        var il = method.GetILGenerator();
        LocalBuilder count = il.DeclareLocal(typeof(int));
        Label loop = il.DefineLabel();
        Label check = il.DefineLabel();
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Stloc, count);
        il.Emit(OpCodes.Br_S, check);
        il.MarkLabel(loop);
        il.Emit(OpCodes.Ldloc, count);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Stloc, count);
        il.MarkLabel(check);
        il.Emit(OpCodes.Ldloc, count);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Blt_S, loop);
        il.Emit(OpCodes.Ldloc, count);
        il.Emit(OpCodes.Ret);

        const int target = 400;
        var counter = builder.CreateType()!.GetMethod("CountTo")!;
        Console.WriteLine("starting emitted CountTo");
        int result = (int)counter.Invoke(null, [target])!;
        if (result != target) throw new InvalidOperationException("The emitted loop returned an unexpected count.");
        Console.WriteLine($"count={result}");
    }

    private static ModuleBuilder CreateEmitModule(string name) =>
        AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(name), AssemblyBuilderAccess.Run).DefineDynamicModule(name);

    private static void ExpectClosedType(Action define)
    {
        try
        {
            define();
        }
        catch (InvalidOperationException)
        {
            return;
        }

        throw new InvalidOperationException("CreateType left the TypeBuilder open for definitions.");
    }
}
