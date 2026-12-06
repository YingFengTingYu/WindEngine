using IronPython.Runtime;
using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;
using Microsoft.Scripting;
using Microsoft.Scripting.Runtime;
using System.Numerics;
using System.Reflection;

public static partial class IronPythonProbe
{
    public static void PythonIntegerType() => WritePythonType(typeof(int), 42);
    public static void PythonBigIntegerType() => WritePythonType(typeof(BigInteger), new BigInteger(42));
    public static void PythonStringType() => WritePythonType(typeof(string), "score");
    public static void PythonTupleType() => WritePythonType(typeof(PythonTuple), new PythonTuple(new object[] { 7, "lap" }));

    private static void WritePythonType(Type clrType, object instance)
    {
        PythonType type = DynamicHelpers.GetPythonTypeFromType(clrType);
        Console.WriteLine($"name={PythonType.Get__name__(type)}");
        Console.WriteLine($"cache={ReferenceEquals(type, DynamicHelpers.GetPythonTypeFromType(clrType))}/{ReferenceEquals(type, DynamicHelpers.GetPythonType(instance))}");
    }

    public static void PythonTypeReflectionFlags()
    {
        Console.WriteLine($"managed={typeof(PythonType).IsSealed}/{typeof(TypeProbeHost).IsSealed}/{typeof(DynamicRuntimeHostingProvider).IsSealed}");
        Console.WriteLine($"framework={typeof(int).IsSealed}/{typeof(int[]).IsSealed}/{typeof(Array).IsSealed}/{typeof(int).MakeByRefType().IsSealed}/{typeof(List<>).GetGenericArguments()[0].IsSealed}");
        WriteVisibility("public", typeof(IronPythonProbe));
        WriteVisibility("internal", typeof(InternalTypeProbe));
        WriteVisibility("nested-public", typeof(PublicNestedTypeProbe));
        WriteVisibility("nested-private", typeof(TypeProbeHost));
        WriteVisibility("array", typeof(InternalTypeProbe[]));
        WriteVisibility("pointer", typeof(InternalTypeProbe).MakePointerType());
        WriteVisibility("generic-parameter", typeof(List<>).GetGenericArguments()[0]);
    }

    private static void WriteVisibility(string name, Type type) =>
        Console.WriteLine($"{name}={type.IsPublic}/{type.IsNotPublic}/{type.IsNestedPublic}/{type.IsVisible}");

    public static void PythonMethodBaseDefinition()
    {
        MethodInfo method = typeof(DerivedMethodProbe).GetMethod(nameof(OriginalMethodProbe.Convert)).MakeGenericMethod(typeof(string));
        MethodInfo ancestor = method.GetRuntimeBaseDefinition();
        Console.WriteLine($"overridden={ancestor.DeclaringType.Name}/{ancestor.IsGenericMethodDefinition}/{ancestor == method.GetBaseDefinition()}");
        MethodInfo hidden = typeof(DerivedMethodProbe).GetMethod(nameof(DerivedMethodProbe.Reset));
        Console.WriteLine($"hidden={hidden.GetRuntimeBaseDefinition() == hidden}");
        MethodInfo existing = typeof(int).GetMethod(nameof(ToString), Type.EmptyTypes);
        Console.WriteLine($"framework={existing.GetRuntimeBaseDefinition().DeclaringType.Name}");
        try
        {
            RuntimeReflectionExtensions.GetRuntimeBaseDefinition(null!);
        }
        catch (ArgumentNullException exception)
        {
            Console.WriteLine($"null={exception.ParamName}");
        }
    }

    private static CodeContext CreateTypeProbeContext()
    {
        var options = new Dictionary<string, object> { ["NoImportLib"] = true };
        var configuration = new DlrConfiguration(false, false, options);
        var manager = new ScriptDomainManager(new TypeProbeHost(), configuration);
        var python = (PythonContext)Activator.CreateInstance(typeof(PythonContext), manager, options);
        return new ModuleContext(new PythonDictionary(), python).GlobalContext;
    }

    public static void PythonTypeMemberLookup()
    {
        CodeContext context = CreateTypeProbeContext();
        CheckMemberLookup(context, typeof(PythonTuple), "count");
        CheckMemberLookup(context, typeof(string), "upper");
        CheckMemberLookup(context, typeof(BigInteger), "__add__");
        CheckMemberLookup(context, typeof(int), "bit_length");
    }

    private static void CheckMemberLookup(CodeContext context, Type clrType, string member)
    {
        PythonType type = DynamicHelpers.GetPythonTypeFromType(clrType);
        PythonTuple mro = PythonType.Get__mro__(type);
        Console.WriteLine($"mro={PythonType.Get__name__(type)}/{mro.Count}/{ReferenceEquals(type, mro[0])}/{PythonType.Get__name__((PythonType)mro[mro.Count - 1])}");
        Console.WriteLine($"lookup={PythonOps.TryGetBoundAttr(context, type, member, out object value) && value != null}/{PythonOps.TryGetBoundAttr(context, type, "no_such_score_member", out _)}");
    }

    public static void PythonBuiltinMembers() => CheckBuiltinMembers(CreateTypeProbeContext());

    public static void PythonTypeMembers()
    {
        CodeContext context = CreateTypeProbeContext();
        CheckBuiltinMembers(context);
        CheckPythonMembers(context, typeof(int), "__add__", "bit_length");
    }

    private static void CheckBuiltinMembers(CodeContext context)
    {
        CheckPythonMembers(context, typeof(PythonTuple), "count", "index");
        CheckPythonMembers(context, typeof(string), "upper", "split");
        CheckPythonMembers(context, typeof(BigInteger), "__add__", "bit_length");
    }

    private static void CheckPythonMembers(CodeContext context, Type clrType, string member, string secondMember)
    {
        var type = DynamicHelpers.GetPythonTypeFromType(clrType);
        IList<object> names = ((IPythonMembersList)type).GetMemberNames(context);
        bool found = false;
        bool foundSecond = false;
        foreach (object name in names)
        {
            if (name is string text)
            {
                found |= text == member;
                foundSecond |= text == secondMember;
            }
        }

        Console.WriteLine($"members={PythonType.Get__name__(type)}/{found}/{foundSecond}");
    }

    private sealed class TypeProbeHost : DynamicRuntimeHostingProvider
    {
        public override PlatformAdaptationLayer PlatformAdaptationLayer => PlatformAdaptationLayer.Default;
    }

    public class PublicNestedTypeProbe;

    private class OriginalMethodProbe
    {
        public virtual T Convert<T>(T value) => value;
        public virtual void Reset() { }
    }

    private sealed class DerivedMethodProbe : OriginalMethodProbe
    {
        public override T Convert<T>(T value) => value;
        public new void Reset() { }
    }
}

internal class InternalTypeProbe;
