using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using AssemblyStreamTests;

public static class Program
{
    public static void Main(string[] args)
    {
        if (args[0] == nameof(Isolation)) Isolation();
        else if (args[0] == nameof(Collection)) Collection();
        else if (args[0] == nameof(Resolving)) Resolving();
        else if (args[0] == nameof(FallbackBinding)) FallbackBinding();
        else if (args[0] == nameof(CompletedTaskCollection)) CompletedTaskCollection();
        else if (args[0] == nameof(FromResultCollection)) FromResultCollection();
        else if (args[0] == nameof(TypedFromResultCollection)) TypedFromResultCollection();
        else if (args[0] == nameof(FileAssemblyPaths)) FileAssemblyPaths();
        else throw new ArgumentException(args[0]);
    }

    public static void FileAssemblyPaths()
    {
        string firstPath = Path.GetFullPath("StreamFixture.dll");
        string secondPath = Path.GetFullPath("SecondFixture.dll");
        var first = Assembly.LoadFile(firstPath);
        var second = Assembly.LoadFile(secondPath);
        Check(ReferenceEquals(first, Assembly.LoadFile(firstPath)) && !ReferenceEquals(first, second), "file load path identity");
        Check(first.FullName == second.FullName && first.Location == firstPath && second.Location == secondPath, "file locations");
        Check(AssemblyLoadContext.GetLoadContext(first) is { IsCollectible: false } &&
            AssemblyLoadContext.GetLoadContext(second) != AssemblyLoadContext.GetLoadContext(first), "file load contexts");
        Check(Calls(first.GetType("StreamFixture.Entry", true)!) == 0, "file load type metadata");

        string missing = Path.GetFullPath("MissingFixture.dll");
        try { Assembly.LoadFile(missing); throw new Exception("Accepted a missing assembly file."); }
        catch (FileNotFoundException error) { Check(error.FileName == missing, "missing file identity"); }
        try { Assembly.LoadFile("StreamFixture.dll"); throw new Exception("Accepted a relative assembly file."); }
        catch (ArgumentException error) { Check(error.ParamName == "path", "relative file parameter"); }
    }

    public static void Isolation()
    {
        var @default = AssemblyLoadContext.Default;
        var first = new AssemblyLoadContext("first", false);
        var second = new AssemblyLoadContext("second", true);
        var third = new AssemblyLoadContext(null, true);
        Check(first.Name == "first" && second.Name == "second" && third.Name == null, "context names");
        Check(!first.IsCollectible && second.IsCollectible && third.IsCollectible && !@default.IsCollectible, "collectibility");

        // Both contexts deliberately load the same assembly identity and MVID.
        var one = Load(first, Data.Fixture());
        var two = Load(second, Data.Fixture());
        var other = Load(third, Data.Other());
        Check(one != two && two != other && one.FullName == two.FullName && two.FullName == other.FullName, "assembly identity");
        Check(!one.IsCollectible && two.IsCollectible && other.IsCollectible, "assembly collectibility");
        Check(Load(first, Data.Fixture()) == one && Load(second, Data.Fixture()) == two, "same-context image reuse");
        Check(AssemblyLoadContext.GetLoadContext(one) == first && AssemblyLoadContext.GetLoadContext(two) == second &&
            AssemblyLoadContext.GetLoadContext(other) == third, "assembly ownership");
        Check(AssemblyLoadContext.GetLoadContext(typeof(object).Assembly) == @default, "framework ownership");
        Check(first.LoadFromAssemblyName(one.GetName()) == one && second.LoadFromAssemblyName(two.GetName()) == two, "named assembly binding");
        try { Load(first, Data.Other()); throw new Exception("Accepted a conflicting image."); }
        catch (FileLoadException) { }
        try { @default.LoadFromAssemblyName(one.GetName()); throw new Exception("Published custom image to the default context."); }
        catch (FileNotFoundException) { }

        var dep2 = Load(second, Data.Dependency());
        try { first.LoadFromAssemblyName(dep2.GetName()); throw new Exception("Resolved a dependency from a sibling context."); }
        catch (FileNotFoundException) { }
        var dep1 = Load(first, Data.Dependency());
        Check(dep1 != dep2 && dep1.GetType("StreamDependency.Math") != dep2.GetType("StreamDependency.Math"), "dependency identity");
        var oneType = one.GetType("StreamFixture.Entry", true)!;
        var twoType = two.GetType("StreamFixture.Entry", true)!;
        Check(oneType != twoType && oneType.AssemblyQualifiedName == twoType.AssemblyQualifiedName, "type identity");
        Check(!oneType.IsCollectible && twoType.IsCollectible && twoType.MakeArrayType().IsCollectible, "type collectibility");
        Check(!oneType.GetField("Calls")!.IsCollectible && twoType.GetField("Calls")!.IsCollectible, "field collectibility");
        var list = typeof(List<>).MakeGenericType(twoType);
        var empty = typeof(Enumerable).GetMethod(nameof(Enumerable.Empty))!;
        Check(list.IsCollectible && list.GetMethod("Add")!.IsCollectible && !empty.IsCollectible &&
            empty.MakeGenericMethod(twoType).IsCollectible, "generic member collectibility");
        Check(Answer(oneType) == 42 && Answer(oneType) == 42 && Answer(twoType) == 42 && Answer(other.GetType("StreamFixture.Entry", true)!) == 99,
            "isolated execution");
        Check(Calls(oneType) == 2 && Calls(twoType) == 1, "isolated static fields");
        Check(HasAssembly(first.Assemblies, one) && !HasAssembly(first.Assemblies, two) && HasAssembly(second.Assemblies, two), "context enumeration");
        Check(HasItem(AssemblyLoadContext.All, second) && HasAssembly(AppDomain.CurrentDomain.GetAssemblies(), two), "session enumeration");

        int notifications = 0;
        second.Unloading += context =>
        {
            Check(context == second, "unloading sender");
            notifications++;
        };
        second.Unload();
        second.Unload();
        Check(notifications == 1, "unloading notification");
        Check(AssemblyLoadContext.GetLoadContext(two) == second, "retained assembly ownership");
        Check(!HasItem(AssemblyLoadContext.All, second) && HasAssembly(AppDomain.CurrentDomain.GetAssemblies(), two), "unloading enumeration");
        Check(Answer(twoType) == 42 && Calls(twoType) == 2 && Calls(oneType) == 2, "execution with retained references");
        try { Load(second, Data.Other()); throw new Exception("Admitted an image after unloading."); }
        catch (InvalidOperationException) { }
        try { first.Unload(); throw new Exception("Unloaded a non-collectible context."); }
        catch (InvalidOperationException) { }
        try { @default.Unload(); throw new Exception("Unloaded the default context."); }
        catch (InvalidOperationException) { }
        third.Unload();

        var shared = Load(@default, Data.Dependency());
        var consumer = new AssemblyLoadContext("shared dependency", true);
        var consumerType = Load(consumer, Data.Fixture()).GetType("StreamFixture.Entry", true)!;
        Check(consumer.LoadFromAssemblyName(shared.GetName()) == shared && Answer(consumerType) == 42, "default context fallback");
        consumer.Unload();
    }

    public static void FallbackBinding() => CheckCollection(LoadUseFallbackAndUnload());

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference LoadUseFallbackAndUnload()
    {
        var shared = Load(AssemblyLoadContext.Default, FallbackData.DefaultDependency());
        var context = new AssemblyLoadContext("fallback binding", true);
        var first = Load(context, FallbackData.FirstConsumer()).GetType("FallbackFixture.Entry", true)!;
        Check((int)first.GetMethod("First")!.Invoke(null, null)! == 42, "first reference resolves to the default image");
        var local = Load(context, FallbackData.LocalDependency());
        Check(local != shared && local.FullName == shared.FullName, "an explicit local image may shadow the default image");
        Check(context.LoadFromAssemblyName(shared.GetName()) == local, "a new name lookup selects the local image");
        Check((int)first.GetMethod("Second")!.Invoke(null, null)! == 42, "another TypeRef in the bound module uses the same AssemblyRef");
        var second = Load(context, FallbackData.SecondConsumer()).GetType("FallbackFixture.Entry", true)!;
        Check((int)second.GetMethod("First")!.Invoke(null, null)! == 99, "new consumers can bind to the local image");
        var reference = new WeakReference(context);
        context.Unload();
        return reference;
    }

    public static void CompletedTaskCollection() => CheckCollection(RunTaskCacheCase("CompletedTask"));

    public static void FromResultCollection() => CheckCollection(RunTaskCacheCase("FromResult"));

    public static void TypedFromResultCollection() => CheckCollection(RunTaskCacheCase("TypedFromResult"));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference RunTaskCacheCase(string method)
    {
        var context = new AssemblyLoadContext(method, true);
        using var stream = typeof(Program).Assembly.GetManifestResourceStream("TaskCacheFixture.dll")!;
        var image = context.LoadFromStream(stream);
        image.GetType("TaskCacheCases", true)!.GetMethod(method)!.Invoke(null, null);
        var reference = new WeakReference(context);
        context.Unload();
        return reference;
    }

    public static void Collection() => CheckCollection(LoadAndUnload(false));

    public static void ResolverCollection() => CheckCollection(LoadAndUnload(true));

    private static void CheckCollection(WeakReference reference)
    {
        for (int i = 0; i < 12 && reference.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Check(!reference.IsAlive, "released collectible context");
    }

    public static void Resolving()
    {
        var context = new AssemblyLoadContext("resolving", true);
        var fixture = Load(context, Data.Fixture());
        int order = 0;
        Func<AssemblyLoadContext, AssemblyName, Assembly?> first = (sender, request) =>
        {
            Check(sender == context && request.Name == "StreamDependency", "resolver arguments");
            order = order * 10 + 1;
            return null;
        };
        Func<AssemblyLoadContext, AssemblyName, Assembly?> second = (sender, request) =>
        {
            order = order * 10 + 2;
            return Load(sender, Data.Dependency());
        };
        Func<AssemblyLoadContext, AssemblyName, Assembly?> third = (_, _) => throw new InvalidOperationException("Called after successful resolution.");
        context.Resolving += first;
        context.Resolving += second;
        context.Resolving += third;
        var type = fixture.GetType("StreamFixture.Entry", true)!;
        Check(Answer(type) == 42 && order == 12, "dependency resolver order");
        Check(Answer(type) == 42 && order == 12, "dependency resolver reuse");
        context.Resolving -= first;
        context.Resolving -= second;
        context.Resolving -= third;
        var missing = new AssemblyName("MissingStreamFixture");
        try { context.LoadFromAssemblyName(missing); throw new Exception("A removed resolver ran."); }
        catch (FileNotFoundException) { }
        context.Resolving += (_, _) => fixture;
        try { context.LoadFromAssemblyName(missing); throw new Exception("Accepted a resolver result with a different name."); }
        catch (FileLoadException) { }
        context.Unload();
    }

    public static void RecursiveResolving()
    {
        var context = new AssemblyLoadContext("recursive", true);
        int count = 0;
        context.Resolving += (sender, requested) =>
        {
            count++;
            try { sender.LoadFromAssemblyName(requested); throw new Exception("Accepted a recursive assembly resolution."); }
            catch (FileNotFoundException) { }
            return null;
        };
        try { context.LoadFromAssemblyName(new AssemblyName("MissingRecursiveStreamFixture")); throw new Exception("Resolved a missing recursive image."); }
        catch (FileNotFoundException) { }
        Check(count == 1, "recursive resolver ran once");
        context.Unload();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference LoadAndUnload(bool subscribe)
    {
        var context = new AssemblyLoadContext("releasable", true);
        var image = Load(context, Data.Fixture());
        Load(context, Data.Dependency());
        var type = image.GetType("StreamFixture.Entry", true)!;
        Check(Answer(type) == 42 && Calls(type) == 1, "releasable image execution");
        if (subscribe) context.Resolving += (_, _) => image;
        var reference = new WeakReference(context);
        context.Unload();
        return reference;
    }

    private static bool HasAssembly(IEnumerable<Assembly> assemblies, Assembly wanted)
    {
        foreach (var assembly in assemblies)
        {
            if (assembly == wanted) return true;
        }
        return false;
    }

    private static bool HasItem(IEnumerable<AssemblyLoadContext> contexts, AssemblyLoadContext wanted)
    {
        foreach (var context in contexts)
        {
            if (context == wanted) return true;
        }
        return false;
    }

    private static Assembly Load(AssemblyLoadContext context, byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        return context.LoadFromStream(stream);
    }

    private static int Answer(Type type) => (int)type.GetMethod("Answer")!.Invoke(null, null)!;

    private static int Calls(Type type) => (int)type.GetField("Calls")!.GetValue(null)!;

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
