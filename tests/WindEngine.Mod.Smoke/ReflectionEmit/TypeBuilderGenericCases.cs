using System.Reflection;
using System.Reflection.Emit;
using System.Security;

public interface IGenericEmitScore { }
public class GenericEmitScoreBase { }
public sealed class GenericEmitFirst : GenericEmitScoreBase, IGenericEmitScore { }
public sealed class GenericEmitSecond : GenericEmitScoreBase, IGenericEmitScore { }
public sealed class GenericEmitNoDefault(int score) : GenericEmitScoreBase, IGenericEmitScore
{
    public int Score { get; } = score;
}

[AttributeUsage(AttributeTargets.GenericParameter)]
public sealed class GenericEmitMarkerAttribute : Attribute { }

public static partial class ReflectionEmitCases
{
    public static T GenericEmitSignature<T>(T value) where T : class => value;

    public static void TypeBuilderGenericConstraints()
    {
        var module = CreateEmitModule("GenericEmitConstraints");
        var type = module.DefineType("Game.ScoreBox`1", TypeAttributes.Public);
        var argument = type.DefineGenericParameters("TScore")[0];
        argument.SetGenericParameterAttributes(GenericParameterAttributes.ReferenceTypeConstraint | GenericParameterAttributes.DefaultConstructorConstraint);
        argument.SetBaseTypeConstraint(typeof(GenericEmitScoreBase));
        argument.SetInterfaceConstraints(typeof(IGenericEmitScore));
        argument.SetCustomAttribute(new CustomAttributeBuilder(typeof(GenericEmitMarkerAttribute).GetConstructor(Type.EmptyTypes)!, []));
        if (!ReferenceEquals(type.GetGenericArguments()[0], argument) || argument.BaseType != typeof(GenericEmitScoreBase))
            throw new InvalidOperationException("The type builder lost its parameter metadata.");

        var counter = type.DefineField("counter", typeof(int), FieldAttributes.Private | FieldAttributes.Static);
        var add = type.DefineMethod("Add", MethodAttributes.Public | MethodAttributes.Static, typeof(int), [typeof(int)]);
        var il = add.GetILGenerator();
        il.Emit(OpCodes.Ldsfld, counter);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Stsfld, counter);
        il.Emit(OpCodes.Ret);

        // Copy the signature before declaring the destination parameters, as DLR does.
        var template = typeof(ReflectionEmitCases).GetMethod(nameof(GenericEmitSignature))!;
        var echo = type.DefineMethod("Echo", MethodAttributes.Public | MethodAttributes.Static);
        echo.SetSignature(template.ReturnType, null, null, [template.GetParameters()[0].ParameterType], null, null);
        var item = echo.DefineGenericParameters("TItem")[0];
        item.SetGenericParameterAttributes(template.GetGenericArguments()[0].GenericParameterAttributes);
        item.SetBaseTypeConstraint(argument);
        il = echo.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.EmitCall(OpCodes.Call, template, null);
        il.Emit(OpCodes.Ret);

        var definition = type.CreateType()!;
        var parameter = definition.GetGenericArguments()[0];
        var constraints = parameter.GetGenericParameterConstraints();
        if (parameter.GenericParameterAttributes != argument.GenericParameterAttributes || constraints.Length != 2 ||
            constraints[0] != typeof(IGenericEmitScore) || constraints[1] != typeof(GenericEmitScoreBase) ||
            parameter.GetCustomAttribute<GenericEmitMarkerAttribute>() is null)
            throw new InvalidOperationException("The created type lost its constraints.");
        RejectGenericArgument(() => definition.MakeGenericType(typeof(object)));
        RejectGenericArgument(() => definition.MakeGenericType(typeof(GenericEmitNoDefault)));

        var first = definition.MakeGenericType(typeof(GenericEmitFirst));
        var second = definition.MakeGenericType(typeof(GenericEmitSecond));
        if (first.GetConstructor(Type.EmptyTypes)!.Invoke([]).GetType() != first)
            throw new InvalidOperationException("The constructed type did not produce an instance.");

        var firstAdd = first.GetMethod("Add")!;
        var secondAdd = second.GetMethod("Add")!;
        int firstScore = (int)firstAdd.Invoke(null, [3])!;
        int secondScore = (int)secondAdd.Invoke(null, [7])!;
        int next = (int)firstAdd.Invoke(null, [2])!;
        if (firstScore != 3 || secondScore != 7 || next != 5)
            throw new InvalidOperationException("Constructed types shared static fields.");

        var echoDefinition = first.GetMethod("Echo")!;
        var methodParameter = echoDefinition.GetGenericArguments()[0];
        if (echoDefinition.ReturnType != methodParameter || echoDefinition.GetParameters()[0].ParameterType != methodParameter ||
            methodParameter.GenericParameterPosition != 0)
            throw new InvalidOperationException("The copied signature did not bind to the emitted method parameter.");
        RejectGenericArgument(() => echoDefinition.MakeGenericMethod(typeof(GenericEmitSecond)));
        var value = new GenericEmitFirst();
        if (!ReferenceEquals(echoDefinition.MakeGenericMethod(typeof(GenericEmitFirst)).Invoke(null, [value]), value))
            throw new InvalidOperationException("The constructed generic method returned a different object.");

        CheckDeferredGenericConstraints(module, type, echo);
        Console.WriteLine($"closed counters={firstScore}/{secondScore}/{next}");
        Console.WriteLine("type, method and emitted call constraints enforced");
    }

    public static void TypeBuilderGenericMapping()
    {
        var module = CreateEmitModule("GenericEmitMapping");
        var holder = module.DefineType("Game.Holder`1", TypeAttributes.Public);
        var input = holder.DefineGenericParameters("T")[0];
        var slot = holder.DefineField("Value", input, FieldAttributes.Public);
        var constructor = holder.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [input]);
        var il = constructor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes)!);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Stfld, TypeBuilder.GetField(holder, slot));
        il.Emit(OpCodes.Ret);

        var identity = holder.DefineMethod("Identity", MethodAttributes.Public | MethodAttributes.Static);
        var identityType = identity.DefineGenericParameters("U")[0];
        identity.SetReturnType(identityType);
        identity.SetParameters(identityType);
        il = identity.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ret);

        var bridge = module.DefineType("Game.Bridge`1", TypeAttributes.Public);
        var output = bridge.DefineGenericParameters("TBridge")[0];
        var parent = holder.MakeGenericType(output);
        bridge.SetParent(parent);
        var bridgeConstructor = bridge.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [output]);
        il = bridgeConstructor.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Call, TypeBuilder.GetConstructor(parent, constructor));
        il.Emit(OpCodes.Ret);

        var read = bridge.DefineMethod("Read", MethodAttributes.Public, output, Type.EmptyTypes);
        var projected = TypeBuilder.GetMethod(parent, identity);
        if (projected.DeclaringType != parent || projected.DeclaringType.GetGenericTypeDefinition() != holder)
            throw new InvalidOperationException("The mapped method lost its projected declaring type.");
        var mapped = projected.MakeGenericMethod(output);
        il = read.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, TypeBuilder.GetField(parent, slot));
        il.Emit(OpCodes.Call, mapped);
        il.Emit(OpCodes.Ret);

        var openList = typeof(List<>);
        var element = output.MakeArrayType();
        if (element.GetElementType() != output) throw new InvalidOperationException("The array lost its builder element type.");
        var closedList = openList.MakeGenericType(element);
        var count = bridge.DefineMethod("CountAfterAdd", MethodAttributes.Public | MethodAttributes.Static, typeof(int), Type.EmptyTypes);
        il = count.GetILGenerator();
        il.Emit(OpCodes.Newobj, TypeBuilder.GetConstructor(closedList, openList.GetConstructor(Type.EmptyTypes)!));
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Newarr, output);
        il.Emit(OpCodes.Callvirt, TypeBuilder.GetMethod(closedList, openList.GetMethod("Add")!));
        il.Emit(OpCodes.Callvirt, TypeBuilder.GetMethod(closedList, openList.GetMethod("get_Count")!));
        il.Emit(OpCodes.Ret);

        RejectGenericArgument(() => TypeBuilder.GetMethod(typeof(List<int>), openList.GetMethod("Add")!));
        holder.CreateType();
        var concrete = bridge.CreateType()!.MakeGenericType(typeof(int));
        var value = concrete.GetConstructor([typeof(int)])!.Invoke([42]);
        int score = (int)concrete.GetMethod("Read")!.Invoke(value, [])!;
        int total = (int)concrete.GetMethod("CountAfterAdd")!.Invoke(null, [])!;
        if (score != 42 || total != 1) throw new InvalidOperationException("Mapped generic members did not execute.");
        Console.WriteLine($"mapped score={score} list count={total}");
    }

    private static void CheckDeferredGenericConstraints(ModuleBuilder module, TypeBuilder type, MethodBuilder echo)
    {
        var invalidParent = type.MakeGenericType(typeof(object));
        var invalidBase = module.DefineType("Game.InvalidBase", TypeAttributes.Abstract | TypeAttributes.Sealed, invalidParent);
        bool invalidBaseRejected = false;
        try { invalidBase.CreateType(); }
        catch (TypeLoadException) { invalidBaseRejected = true; }
        if (!invalidBaseRejected) throw new InvalidOperationException("The emitted generic base violated its type constraints.");

        var projected = TypeBuilder.GetMethod(type.MakeGenericType(typeof(GenericEmitFirst)), echo);
        var invalidMethod = projected.MakeGenericMethod(typeof(GenericEmitSecond));
        var caller = module.DefineType("Game.MethodCaller", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var invoke = caller.DefineMethod("Invoke", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes);
        var il = invoke.GetILGenerator();
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Call, invalidMethod);
        il.Emit(OpCodes.Pop);
        il.Emit(OpCodes.Ret);
        try { caller.CreateType()!.GetMethod("Invoke")!.Invoke(null, []); }
        catch (TargetInvocationException error) when (error.InnerException is VerificationException) { return; }
        throw new InvalidOperationException("The emitted call violated its method constraints.");
    }

    private static void RejectGenericArgument(Action action)
    {
        try { action(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Expected an invalid generic argument to be rejected.");
    }
}
