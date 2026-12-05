using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

internal static class Program
{
    private static void Main(string[] args)
    {
        if (args is ["--runtime"])
        {
            Console.WriteLine($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}");
            return;
        }
        typeof(ValidatedCases).GetMethod(args.Single(), BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null);
    }
}

public static partial class ValidatedCases
{
    private sealed class Payload;

    private sealed class Finalizable
    {
        internal static int Completed;

        ~Finalizable() => Completed++;
    }

    public static void ObjectConstructor()
    {
        object first = new object();
        object second = new object();
        Console.WriteLine($"identity={ReferenceEquals(first, first)}/{ReferenceEquals(first, second)}");
    }

    public static void ObjectGetType()
    {
        object payload = new Payload();
        object boxed = 37;
        object text = "score";
        Console.WriteLine($"types={payload.GetType() == typeof(Payload)}/{boxed.GetType() == typeof(int)}/{text.GetType() == typeof(string)}");
        ReportFailure("null", () => ((object)null!).GetType());
    }

    public static void GarbageCollect()
    {
        object alive = new Payload();
        var weak = new WeakReference(alive);
        GC.Collect();
        Console.WriteLine($"alive={weak.IsAlive}");
        GC.KeepAlive(alive);
    }

    public static void GarbageKeepAlive()
    {
        GC.KeepAlive(new Payload());
        Console.WriteLine("keep-object=returned");
        GC.KeepAlive(null);
        Console.WriteLine("keep-null=returned");
    }

    public static void GarbageCollectOverloads()
    {
        GC.Collect(0);
        Console.WriteLine("generation=returned");
        GC.Collect(0, GCCollectionMode.Forced);
        Console.WriteLine("mode=returned");
        GC.Collect(0, GCCollectionMode.Forced, true);
        Console.WriteLine("blocking=returned");
        GC.Collect(0, GCCollectionMode.Forced, true, true);
        Console.WriteLine("compacting=returned");

        ReportFailure("negative-generation", () => GC.Collect(-1));
        ReportFailure("invalid-mode", () => GC.Collect(0, (GCCollectionMode)(-1)));
        ReportFailure("negative-blocking-generation", () => GC.Collect(-1, GCCollectionMode.Forced, false));
        ReportFailure("invalid-compacting-mode", () => GC.Collect(0, (GCCollectionMode)99, false, false));
    }

    public static void GarbageWaitForPendingFinalizers()
    {
        AllocateFinalizable();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        Console.WriteLine($"completed={Finalizable.Completed}");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AllocateFinalizable() => _ = new Finalizable();

    public static void StringLength()
    {
        string empty = string.Empty;
        string text = "A\0\U0001F31F";
        Console.WriteLine($"lengths={empty.Length}/{text.Length}");
        ReportFailure("null", () => _ = ((string)null!).Length);
    }

    public static void StringCharacter()
    {
        string text = "A\0\U0001F31F";
        Console.WriteLine($"code-units={(int)text[0]}/{(int)text[1]}/{(int)text[2]}/{(int)text[3]}");
        ReportFailure("negative", () => _ = text[-1]);
        ReportFailure("end", () => _ = text[text.Length]);
    }

    public static void TypeGetTypeFromHandle()
    {
        RuntimeTypeHandle guest = typeof(Payload).TypeHandle;
        RuntimeTypeHandle platform = typeof(List<int>).TypeHandle;
        Console.WriteLine($"types={Type.GetTypeFromHandle(guest) == typeof(Payload)}/{Type.GetTypeFromHandle(platform) == typeof(List<int>)}");
        Console.WriteLine($"default-is-null={Type.GetTypeFromHandle(default) == null}");
    }

    private static void ReportFailure(string label, Action invoke)
    {
        try
        {
            invoke();
            Console.WriteLine($"{label}=returned");
        }
        catch (ArgumentException error)
        {
            Console.WriteLine($"{label}={error.GetType().Name}/{error.ParamName}");
        }
        catch (Exception error)
        {
            Console.WriteLine($"{label}={error.GetType().Name}");
        }
    }
}
