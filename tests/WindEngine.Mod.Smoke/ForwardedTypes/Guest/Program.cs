using System.Reflection;
using System.Runtime.Loader;

public static class Program
{
    private static string fixtureDirectory = "/package";

    public static void Main(string[] args)
    {
        fixtureDirectory = args[1];
        AssemblyLoadContext.Default.Resolving += (context, identity) =>
        {
            string path = Path.Combine(fixtureDirectory, identity.Name + ".dll");
            return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
        };

        switch (args[0])
        {
            case nameof(NoForwarders): NoForwarders(); break;
            case nameof(Package): Package(); break;
            case nameof(Framework): Framework(); break;
            case nameof(PartialFailures): PartialFailures(); break;
            case nameof(NestedLoadFailure): NestedLoadFailure(); break;
            default: throw new ArgumentException(args[0]);
        }
    }

    public static void NoForwarders()
    {
        var image = typeof(Program).Assembly;
        var types = image.GetForwardedTypes();
        Dump(types);
        Console.WriteLine("reusedEmpty=" + ReferenceEquals(types, image.GetForwardedTypes()));
        Dump(typeof(object).Assembly.GetForwardedTypes());
    }

    public static void Package()
    {
        var facade = Assembly.Load("ForwardedFacade");
        var types = facade.GetForwardedTypes();
        Dump(types);
        Console.WriteLine("sameType=" + ReferenceEquals(types[1], Assembly.Load("ForwardedImplementation").GetType("Forwarded.Fixture.Outer")));
        types[0] = typeof(object);
        Console.WriteLine("unmodified=" + facade.GetForwardedTypes()[0].FullName);
    }

    public static void Framework()
    {
        var image = Assembly.Load("System.Runtime");
        Dump(image.GetForwardedTypes());
    }

    public static void PartialFailures() => DumpTypeLoadFailure(ReadImage("ForwardedPartial.bin"));

    public static void NestedLoadFailure()
    {
        ReadImage("ForwardedNestedTarget.bin");
        DumpTypeLoadFailure(ReadImage("ForwardedNestedFacade.bin"));
    }

    private static Assembly ReadImage(string name)
    {
        var data = File.ReadAllBytes(Path.Combine(fixtureDirectory, name));
        return AssemblyLoadContext.Default.LoadFromStream(new MemoryStream(data));
    }

    private static void DumpTypeLoadFailure(Assembly image)
    {
        try
        {
            image.GetForwardedTypes();
            throw new InvalidOperationException("Expected the partially resolvable facade to fail.");
        }
        catch (ReflectionTypeLoadException failure)
        {
            Dump(failure.Types);
            foreach (var error in failure.LoaderExceptions)
            {
                Console.WriteLine(error == null ? "no-error" : error.GetType().FullName);
                if (error != null) Console.WriteLine("identities=" + error.Message.Contains("ForwardedMissing") + "/" +
                    error.Message.Contains("Forwarded.Fixture.Deleted"));
            }
        }
    }

    private static void Dump(Type?[] types)
    {
        Console.WriteLine(types.GetType().FullName + " length=" + types.Length);
        foreach (var type in types)
        {
            Console.WriteLine(type == null ? "no-type" : type.MetadataToken + " " + type.FullName + " " + type.Assembly.GetName().Name);
        }
    }
}
