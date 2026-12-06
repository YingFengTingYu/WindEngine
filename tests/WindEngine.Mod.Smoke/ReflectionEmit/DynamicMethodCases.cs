using System.Reflection;
using System.Reflection.Emit;
using System.Security;

public static partial class ReflectionEmitCases
{
    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(OpenDynamicScore): OpenDynamicScore(); break;
            case nameof(BoundDynamicScore): BoundDynamicScore(); break;
            case nameof(ScopedDynamicScore): ScopedDynamicScore(); break;
            case nameof(InvalidDynamicMethods): InvalidDynamicMethods(); break;
            case nameof(FilteredHandlers): FilteredHandlers(); break;
            case nameof(ManagedIndirectCall): ManagedIndirectCall(); break;
            case nameof(TypeBuilderBasics): TypeBuilderBasics(); break;
            case nameof(TypeBuilderMemberMetadata): TypeBuilderMemberMetadata(); break;
            case nameof(TypeBuilderGenericConstraints): TypeBuilderGenericConstraints(); break;
            case nameof(TypeBuilderGenericMapping): TypeBuilderGenericMapping(); break;
            case nameof(TypeBuilderInstructionBudget): TypeBuilderInstructionBudget(); break;
            default: throw new ArgumentException(args[0]);
        }
    }

    public static void OpenDynamicScore()
    {
        var method = new DynamicMethod("AwardScore", typeof(int), [typeof(int), typeof(int)]);
        var il = method.GetILGenerator(32);
        Console.WriteLine(ReferenceEquals(il, method.GetILGenerator()));
        Console.WriteLine($"{method.Name}/{method.ReturnType.Name}/{method.DeclaringType == null}/{method.InitLocals}");

        var score = il.DeclareLocal(typeof(int));
        var negative = il.DefineLabel();
        var done = il.DefineLabel();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Blt_S, negative);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Mul);
        il.Emit(OpCodes.Stloc, score);
        il.Emit(OpCodes.Br_S, done);
        il.MarkLabel(negative);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Stloc, score);
        il.MarkLabel(done);
        il.Emit(OpCodes.Ldloc, score);
        il.Emit(OpCodes.Ret);

        var first = (Func<int, int, int>)method.CreateDelegate(typeof(Func<int, int, int>));
        MethodInfo reflected = method;
        var second = reflected.CreateDelegate<Func<int, int, int>>();
        Console.WriteLine(first(6, 7));
        Console.WriteLine(second(-1, 7));
        Console.WriteLine(second(3, 5));
        Console.WriteLine($"{first.Method.Name}/{first.Method.DeclaringType == null}/{first.Method.GetParameters().Length}");
    }

    public static void BoundDynamicScore()
    {
        var method = new DynamicMethod("RoundScore", typeof(int), [typeof(Scoreboard), typeof(int)], false);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Callvirt, typeof(Scoreboard).GetMethod(nameof(Scoreboard.Award))!);
        il.Emit(OpCodes.Ret);

        var board = new Scoreboard();
        var bound = (Func<int, int>)method.CreateDelegate(typeof(Func<int, int>), board);
        var otherBoard = new Scoreboard();
        var unbound = (Func<Scoreboard, int, int>)method.CreateDelegate(typeof(Func<Scoreboard, int, int>));
        Console.WriteLine(ReferenceEquals(bound.Target, board));
        Console.WriteLine(bound(12));
        Console.WriteLine(unbound(otherBoard, 7));
        Console.WriteLine(bound(6));
    }

    public static void ScopedDynamicScore()
    {
        var byOwner = new DynamicMethod("OwnerScore", typeof(int), [typeof(int)], typeof(ReflectionEmitCases), false);
        var il = byOwner.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(ReflectionEmitCases).GetMethod(nameof(PrivateScore), BindingFlags.Static | BindingFlags.NonPublic)!);
        il.Emit(OpCodes.Ret);
        Console.WriteLine(((Func<int, int>)byOwner.CreateDelegate(typeof(Func<int, int>)))(5));

        var byModule = new DynamicMethod("ModuleScore", typeof(int), [typeof(int)], typeof(ReflectionEmitCases).Module, false);
        il = byModule.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(ReflectionEmitCases).GetMethod(nameof(InternalScore), BindingFlags.Static | BindingFlags.NonPublic)!);
        il.Emit(OpCodes.Ret);
        Console.WriteLine(((Func<int, int>)byModule.CreateDelegate(typeof(Func<int, int>)))(9));
    }

    public static void InvalidDynamicMethods()
    {
        try { _ = new DynamicMethod(null!, typeof(int), null); }
        catch (ArgumentNullException e) { Console.WriteLine(e.ParamName); }
        try { _ = new DynamicMethod("void-argument", typeof(int), [typeof(void)]); }
        catch (ArgumentException e) { Console.WriteLine(e.GetType().Name); }
        try { _ = new DynamicMethod("interface-owner", typeof(int), null, typeof(IDisposable)); }
        catch (ArgumentException e) { Console.WriteLine(e.GetType().Name); }

        var empty = new DynamicMethod("empty", null, null);
        try { _ = empty.CreateDelegate(typeof(Action)); }
        catch (InvalidOperationException e) { Console.WriteLine(e.GetType().Name); }
        empty.GetILGenerator().Emit(OpCodes.Ret);
        empty.CreateDelegate<Action>()();

        var value = new DynamicMethod("value", typeof(int), null);
        var il = value.GetILGenerator();
        il.Emit(OpCodes.Ldc_I4, 62);
        il.Emit(OpCodes.Ret);
        try { _ = value.CreateDelegate(typeof(Action)); }
        catch (ArgumentException e) { Console.WriteLine(e.GetType().Name); }
        Console.WriteLine(value.CreateDelegate<Func<int>>()());
    }

    public static void DynamicMethodPolicy()
    {
        try { _ = new DynamicMethod("skip-owner", null, null, typeof(ReflectionEmitCases), true); }
        catch (SecurityException) { Console.WriteLine("owner visibility checks enforced"); }
        try { _ = new DynamicMethod("skip-module", null, null, typeof(ReflectionEmitCases).Module, true); }
        catch (SecurityException) { Console.WriteLine("module visibility checks enforced"); }
        var restricted = new DynamicMethod("caller-access", typeof(int), [typeof(int)], true);
        var body = restricted.GetILGenerator();
        body.Emit(OpCodes.Ldarg_0);
        body.Emit(OpCodes.Call, typeof(ReflectionEmitCases).GetMethod(nameof(PrivateScore), BindingFlags.Static | BindingFlags.NonPublic)!);
        body.Emit(OpCodes.Ret);
        Console.WriteLine($"restricted caller private score={restricted.CreateDelegate<Func<int, int>>()(5)}");
        var external = new DynamicMethod("external-access", typeof(object), [typeof(object)], true);
        body = external.GetILGenerator();
        body.Emit(OpCodes.Ldarg_0);
        body.Emit(OpCodes.Call, typeof(object).GetMethod("MemberwiseClone", BindingFlags.NonPublic | BindingFlags.Instance)!);
        body.Emit(OpCodes.Ret);
        try { external.CreateDelegate<Func<object, object>>(); }
        catch (MethodAccessException) { Console.WriteLine("external nonpublic access denied"); }
        try { _ = new DynamicMethod("raw-il", null, null).GetDynamicILInfo(); }
        catch (PlatformNotSupportedException) { Console.WriteLine("raw IL unavailable"); }
        try
        {
            var indirect = new DynamicMethod("native-indirect", null, null).GetILGenerator();
            indirect.EmitCalli(OpCodes.Calli, System.Runtime.InteropServices.CallingConvention.Cdecl, null, null);
        }
        catch (PlatformNotSupportedException) { Console.WriteLine("native indirect calls unavailable"); }

        var anonymous = new DynamicMethod("private-access", typeof(int), [typeof(int)]);
        var il = anonymous.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(ReflectionEmitCases).GetMethod(nameof(PrivateScore), BindingFlags.Static | BindingFlags.NonPublic)!);
        il.Emit(OpCodes.Ret);
        try { _ = anonymous.CreateDelegate<Func<int, int>>()(5); }
        catch (MethodAccessException)
        {
            Console.WriteLine("anonymous private access denied");
        }
    }

    private static int PrivateScore(int round) => round * 9;

    internal static int InternalScore(int round) => round + 30;

    public sealed class Scoreboard
    {
        private int total;

        public int Award(int points) => total += points;
    }
}
