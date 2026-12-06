using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

public static partial class ValidatedCases
{
    [ComImport, Guid("D8FC3D37-E8AA-4533-8D09-6610767EB581")]
    private interface IDeclaredGuid;

    [Guid("8E027F7D-C73C-4D69-967B-36642EC7F53E")]
    private class DeclaredGuid<T>;

    private sealed class InheritsGuid : DeclaredGuid<int>;

    [Guid("00000000-0000-0000-0000-000000000000")]
    private sealed class ExplicitZeroGuid;

    private sealed class SynthesizedGuid<T>;

    private interface IEmptyGuid;

    private interface IMethodGuid<T>
    {
        int GetScore(T prize, int[,] bonuses, out bool applied);
        Dictionary<int, T[]> Update(List<T> prizes);
        [ComVisible(false)] void Omitted();
        TGeneric Generic<TGeneric>(TGeneric value);
        public const int StartingScore = 3;
    }

    public static void TypeGuidAttributes()
    {
        PrintGuid("declared", typeof(IDeclaredGuid));
        PrintGuid("generic-definition", typeof(DeclaredGuid<>));
        PrintGuid("generic-constructed", typeof(DeclaredGuid<string>));
        PrintGuid("derived", typeof(InheritsGuid));
        PrintGuid("explicit-zero", typeof(ExplicitZeroGuid));
        PrintGuid("core-interface", typeof(ITypeInfo));
    }

    public static void TypeGuidSynthesis()
    {
        PrintGuid("nested", typeof(SynthesizedGuid<>));
        PrintGuid("closed-int", typeof(SynthesizedGuid<int>));
        PrintGuid("closed-string", typeof(SynthesizedGuid<string>));
        PrintGuid("empty-interface", typeof(IEmptyGuid));
        PrintGuid("generic-interface", typeof(IMethodGuid<>));
        PrintGuid("closed-interface", typeof(IMethodGuid<int>));
        PrintGuid("core-generic-interface", typeof(ICollection<string>));
    }

    public static void TypeGuidFrameworkVersions()
    {
        int version = typeof(int).Assembly.GetName().Version!.Major;
        (string integer, string list) = version switch
        {
            10 => ("d39d8964-2101-3787-b347-cc09f204ec2f", "877faee2-dc5e-3440-ab38-d96149604d0f"),
            11 => ("5db9eac5-81e2-3fa9-b4c4-497f5ed36dfa", "f8273d66-20ce-3d34-b7cd-6aa2bd11fa26"),
            _ => throw new NotSupportedException("Framework version has no GUID observation.")
        };
        if (typeof(int).GUID.ToString() != integer || typeof(List<int>).GUID.ToString() != list)
        {
            throw new InvalidOperationException("Generated framework GUID differs from the defining assembly version's result.");
        }
        Console.WriteLine("framework-guids-match-defining-version");
    }

    public static void TypeGuidConstructedShapes()
    {
        PrintGuid("array", typeof(DeclaredGuid<int>[]));
        PrintGuid("matrix", typeof(int[,]));
        PrintGuid("pointer", typeof(int).MakePointerType());
        PrintGuid("byref", typeof(int).MakeByRefType());
        PrintGuid("generic-parameter", typeof(SynthesizedGuid<>).GetGenericArguments()[0]);
    }

    private static void PrintGuid(string label, Type type) => Console.WriteLine(label + "=" + type.GUID.ToString());
}
