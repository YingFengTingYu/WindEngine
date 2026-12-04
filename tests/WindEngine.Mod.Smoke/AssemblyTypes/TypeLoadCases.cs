using System.Reflection;
using System.Runtime.Loader;

namespace QuestPack;

public static class TypeLoadCases
{
    public static void Run(string which)
    {
        switch (which)
        {
            case nameof(PartialFailure): PartialFailure(); break;
            case nameof(PrivateFailures): PrivateFailures(); break;
            case nameof(LoadDependency): LoadDependency(); break;
            case nameof(FilterMissingDependency): FilterMissingDependency(); break;
            case nameof(FilterWithDependency): FilterWithDependency(); break;
        }
    }

    public static void PartialFailure() => Check(Load("PartiallyLoadableRules.dll"));
    public static void PrivateFailures() => Check(Load("PrivateLoadFailures.dll"));

    public static void LoadDependency()
    {
        Load("TypeEnumerationDependency.dll");
        Check(Load("PartiallyLoadableRules.dll"));
    }

    public static void FilterMissingDependency() => FilterPublicTypes();

    public static void FilterWithDependency()
    {
        Load("TypeEnumerationDependency.dll");
        FilterPublicTypes();
    }

    private static void FilterPublicTypes()
    {
        var module = Load("PartiallyLoadableRules.dll").ManifestModule;
        int calls = 0;
        try
        {
            foreach (var type in module.FindTypes((type, _) => { calls++; return type.IsPublic; }, null))
                Console.WriteLine(type.Name);
        }
        catch (ReflectionTypeLoadException error)
        {
            Console.WriteLine(error.GetType().Name);
            foreach (var child in error.LoaderExceptions) Dump(child!);
        }
        Console.WriteLine("filter-calls=" + calls);
    }

    private static Assembly Load(string name)
    {
        using var image = new MemoryStream(File.ReadAllBytes(name));
        return AssemblyLoadContext.Default.LoadFromStream(image);
    }

    private static void Check(Assembly assembly)
    {
        for (int operation = 0; operation < 5; operation++)
        {
            Console.WriteLine("operation=" + operation);
            try
            {
                IEnumerable<Type> types = operation switch
                {
                    0 => assembly.GetTypes(),
                    1 => assembly.ManifestModule.GetTypes(),
                    2 => assembly.DefinedTypes,
                    3 => assembly.GetExportedTypes(),
                    _ => assembly.ExportedTypes
                };
                Console.WriteLine("returned");
                foreach (var type in types) Console.WriteLine(type.Name);
            }
            catch (ReflectionTypeLoadException error)
            {
                var types = error.Types;
                var errors = error.LoaderExceptions;
                Console.WriteLine(error.GetType().Name + "/" + error.HResult + "/" + types.GetType().Name + "/" + errors.GetType().Name);
                Console.WriteLine("same-arrays=" + ReferenceEquals(types, error.Types) + "/" + ReferenceEquals(errors, error.LoaderExceptions));
                foreach (var type in types) Console.WriteLine(type?.Name ?? "null");
                foreach (var child in errors) Dump(child!);
                Console.WriteLine("contains-loader-message=" + error.Message.Contains(errors[0]!.Message));
                errors[0] = new ReplacedException();
                Console.WriteLine("message-follows-array=" + ((Exception)error).Message.Contains("replacement message"));
            }
            catch (Exception error)
            {
                Dump(error);
            }
        }
    }

    private static void Dump(Exception error)
    {
        Console.WriteLine(error.GetType().Name + "/" + error.HResult);
        if (error is FileNotFoundException missing) Console.WriteLine(missing.FileName);
    }

    private sealed class ReplacedException : Exception
    {
        public override string Message => "replacement message";
    }
}
