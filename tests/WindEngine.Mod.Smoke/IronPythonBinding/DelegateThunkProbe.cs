using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;

internal static class DelegateThunkProbe
{
    private struct Points(int total)
    {
        internal int Total = total;
    }

    private delegate int Award(ref int score, out string note, Points snapshot);

    internal static void Run()
    {
        var helpers = typeof(Expression).Assembly.GetType("System.Dynamic.Utils.DelegateHelpers", throwOnError: true)!;
        var factory = helpers.GetMethod("CreateObjectArrayDelegate", BindingFlags.Static | BindingFlags.NonPublic)!;
        var score = 60;
        Points snapshot = new(15);

        var award = Create(args =>
        {
            ref var copy = ref Unsafe.Unbox<Points>(args[2]);
            args[0] = (int)args[0] + copy.Total;
            args[1] = "applied";
            copy.Total = 999;
            return args[0];
        });
        Console.WriteLine($"copy={award(ref score, out var note, snapshot)}/{score}/{note}/{snapshot.Total}");

        var throws = Create(args =>
        {
            args[0] = 80;
            args[1] = "failed";
            throw new InvalidOperationException();
        });
        try
        {
            throws(ref score, out note, snapshot);
        }
        catch (InvalidOperationException)
        {
            Console.WriteLine($"finally={score}/{note}");
        }

        var wrong = Create(_ => "wrong");
        try
        {
            wrong(ref score, out note, snapshot);
        }
        catch (InvalidCastException)
        {
            Console.WriteLine("return=InvalidCastException");
        }

        Award Create(Func<object[], object> handler) => (Award)factory.Invoke(null, [typeof(Award), handler])!;
    }
}
