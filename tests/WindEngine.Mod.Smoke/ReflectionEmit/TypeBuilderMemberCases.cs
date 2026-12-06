using System.Reflection;
using System.Reflection.Emit;

public interface IEmittedScore
{
    int Score { get; }
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class EmittedMemberMarkerAttribute(string label) : Attribute
{
    public string Label { get; } = label;
}

public static partial class ReflectionEmitCases
{
    public static void TypeBuilderMemberMetadata()
    {
        var module = CreateEmitModule("ScoreMetadata");
        var builder = module.DefineType("Game.EmittedScore", TypeAttributes.Public | TypeAttributes.Sealed);
        builder.AddInterfaceImplementation(typeof(IEmittedScore));
        var attribute = typeof(EmittedMemberMarkerAttribute).GetConstructor([typeof(string)])!;
        builder.SetCustomAttribute(new CustomAttributeBuilder(attribute, ["type"]));

        var field = builder.DefineField("score", typeof(int), FieldAttributes.Static | FieldAttributes.Private);
        var il = builder.DefineTypeInitializer().GetILGenerator();
        il.Emit(OpCodes.Ldc_I4, 31);
        il.Emit(OpCodes.Stsfld, field);
        il.Emit(OpCodes.Ret);

        var getter = builder.DefineMethod("ReadScore", MethodAttributes.Private | MethodAttributes.Virtual |
            MethodAttributes.NewSlot | MethodAttributes.Final | MethodAttributes.SpecialName, typeof(int), Type.EmptyTypes);
        if (!getter.InitLocals) throw new InvalidOperationException("Expected InitLocals by default.");
        getter.InitLocals = false;
        if (getter.InitLocals) throw new InvalidOperationException("Expected InitLocals to be disabled.");
        il = getter.GetILGenerator();
        il.Emit(OpCodes.Ldsfld, field);
        il.Emit(OpCodes.Ret);
        builder.DefineMethodOverride(getter, typeof(IEmittedScore).GetMethod("get_Score")!);

        var setter = builder.DefineMethod("WriteScore", MethodAttributes.Public | MethodAttributes.SpecialName);
        setter.SetSignature(typeof(void), null, null, [typeof(int)], null, null);
        var parameter = setter.DefineParameter(1, ParameterAttributes.Optional, "amount");
        parameter.SetConstant(47);
        parameter.SetCustomAttribute(new CustomAttributeBuilder(attribute, ["parameter"]));
        if (parameter.Name != "amount" || parameter.Position != 1 || !parameter.IsOptional)
            throw new InvalidOperationException("The parameter builder lost its metadata.");
        il = setter.GetILGenerator();
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Stsfld, field);
        il.Emit(OpCodes.Ret);

        var property = builder.DefineProperty("Score", PropertyAttributes.None, typeof(int), Type.EmptyTypes);
        property.SetGetMethod(getter);
        property.SetSetMethod(setter);
        property.SetCustomAttribute(new CustomAttributeBuilder(attribute, ["property"]));

        var type = builder.CreateType()!;
        var score = (IEmittedScore)type.GetConstructor(Type.EmptyTypes)!.Invoke([]);
        int first = score.Score;
        var reflectedProperty = type.GetProperty("Score")!;
        reflectedProperty.SetValue(score, 52);
        int second = score.Score;
        var reflectedParameter = reflectedProperty.SetMethod!.GetParameters()[0];
        var typeLabel = type.GetCustomAttribute<EmittedMemberMarkerAttribute>()!.Label;
        var propertyLabel = reflectedProperty.GetCustomAttribute<EmittedMemberMarkerAttribute>()!.Label;
        var parameterLabel = reflectedParameter.GetCustomAttribute<EmittedMemberMarkerAttribute>()!.Label;
        if (first != 31 || second != 52 || reflectedParameter.Name != "amount" || !reflectedParameter.IsOptional ||
            (int)reflectedParameter.DefaultValue! != 47 || typeLabel != "type" || propertyLabel != "property" || parameterLabel != "parameter")
            throw new InvalidOperationException("The created type lost part of its member metadata or behavior.");
        Console.WriteLine($"score={first}/{second} parameter={reflectedParameter.Name}/{reflectedParameter.DefaultValue}");
        Console.WriteLine($"attributes={typeLabel}/{propertyLabel}/{parameterLabel}");
    }
}
