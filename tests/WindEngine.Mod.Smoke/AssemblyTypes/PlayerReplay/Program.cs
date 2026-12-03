using System.Reflection;
using WindEngine.Mod;

namespace ReflectionReplay;

public static class Awards
{
    [ModImport("bonus")]
    private static int Bonus() => throw new NotSupportedException();

    [ModCallback("score.award.v1")]
    public static int Award(int points)
    {
        // The browser export exposes the same score hook without attaching Lua or JavaScript.
        if (points == -6310) return Checks.FindRules() + Checks.AllocateArray() + Checks.ResolveFrameworkMethod();
        if (points == -6311) return Checks.ResolveDeniedMethod().Name.Length;

        int score = Convert.ToInt32(ModApi.Proceed());
        Checks.FindRules();
        Checks.AllocateArray();
        Checks.ResolveFrameworkMethod();
        if (score < -2000)
        {
            Checks.ResolveDeniedMethod().Invoke(null, null);
            score = -score - 2000;
        }

        return score + 3 + Bonus();
    }
}

public static class Cases
{
    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(Discovery): Discovery(); break;
            case nameof(ArrayType): ArrayType(); break;
            case nameof(FrameworkToken): FrameworkToken(); break;
            case nameof(DefaultDenied): DefaultDenied(); break;
            default: throw new ArgumentException(args[0]);
        }
    }

    public static void Discovery() => Console.WriteLine("rules=" + Checks.FindRules());
    public static void ArrayType() => Console.WriteLine("array=" + Checks.AllocateArray());
    public static void FrameworkToken() => Console.WriteLine("token=" + Checks.ResolveFrameworkMethod());

    public static void DefaultDenied()
    {
        var method = Checks.ResolveDeniedMethod();
        Console.WriteLine("resolved=" + method.Name);
        method.Invoke(null, null);
        Console.WriteLine("executed");
    }
}

internal static class Checks
{
    private static int initialized;

    private interface ICoinRule;

    public sealed class CoinRule : ICoinRule
    {
        static CoinRule() => initialized++;
        public static int Award(int value) => value + 4;
    }

    private sealed class BonusRule : ICoinRule
    {
        static BonusRule() => initialized++;
        private static int Award(int value) => value * 3;
    }

    private sealed class RuleValue<T>(T value)
    {
        public readonly T Value = value;
    }

    internal static int FindRules()
    {
        var expectedModule = typeof(Checks).Module;
        var assembly = expectedModule.Assembly;
        var byAssembly = assembly.GetTypes();
        var byModule = expectedModule.GetTypes();
        var defined = assembly.DefinedTypes;
        Require(defined is TypeInfo[] reflected && reflected.Length == byAssembly.Length && byModule.Length == byAssembly.Length,
            "defined types shape");
        int position = 0;
        int before = initialized;
        var methods = new List<MethodInfo>();
        foreach (var type in defined)
        {
            var descriptor = type.AsType();
            Require(ReferenceEquals(descriptor.GetTypeInfo(), type) && ReferenceEquals(descriptor, byAssembly[position]) &&
                ReferenceEquals(descriptor, byModule[position]), "type descriptor identity");
            position++;
            if (!type.IsInterface && typeof(ICoinRule).IsAssignableFrom(descriptor))
            {
                methods.Add(type.GetDeclaredMethod("Award")!);
            }
        }

        Require(methods.Count == 2 && methods[0].IsPublic && methods[1].IsPrivate && initialized == before, "discovered rule order");
        int value = 5;
        foreach (var method in methods) value = (int)method.Invoke(null, [value])!;
        Require(value == 27 && initialized == 2, "executed rules");
        var open = typeof(RuleValue<>).GetTypeInfo();
        var closed = typeof(RuleValue<int>).GetTypeInfo();
        Require(open.GenericTypeParameters.Length == 1 && closed.GenericTypeParameters.Length == 0 &&
            closed.GetDeclaredField("Value")!.FieldType == typeof(int), "closed generic metadata");
        return value;
    }

    internal static int AllocateArray()
    {
        var vector = (RuleValue<int>[])Array.CreateInstanceFromArrayType(typeof(RuleValue<int>[]), 2);
        vector[1] = new RuleValue<int>(6);
        var matrix = (int[,])Array.CreateInstanceFromArrayType(typeof(int[,]), [2, 3], [-2, 5]);
        matrix[-2, 6] = 23;
        Require(vector[0] == null && matrix.GetType() == typeof(int[,]) && matrix.GetLowerBound(0) == -2 && matrix.GetUpperBound(1) == 7,
            "exact array shape");
        return vector[1].Value + matrix[-2, 6];
    }

    internal static int ResolveFrameworkMethod()
    {
        const int arrayGetterMemberRef = 0x0a001096; // Desktop .NET 10.0.15 System.Private.CoreLib, int[,]::Get.
        var core = typeof(object).Module;
        var getter = (MethodInfo)core.ResolveMethod(arrayGetterMemberRef)!;
        var fromHandle = MethodBase.GetMethodFromHandle(core.ModuleHandle.ResolveMethodHandle(arrayGetterMemberRef));
        Require(getter == fromHandle && getter.DeclaringType == typeof(int[,]) && getter.Name == "Get", "framework MemberRef and handle");
        var values = new int[2, 3];
        values[1, 2] = 17;
        return (int)getter.Invoke(values, [1, 2])!;
    }

    internal static MethodInfo ResolveDeniedMethod()
    {
        var declared = typeof(Environment).GetTypeInfo().GetDeclaredProperty(nameof(Environment.ProcessorCount))!.GetMethod!;
        var resolved = (MethodInfo)declared.Module.ResolveMethod(declared.MetadataToken)!;
        Require(resolved == declared && resolved.Name == "get_ProcessorCount", "unbound method metadata");
        return resolved;
    }

    private static void Require(bool condition, string probe)
    {
        if (!condition) throw new InvalidOperationException("REFLECTION_REPLAY_ASSERTION: " + probe);
    }
}
