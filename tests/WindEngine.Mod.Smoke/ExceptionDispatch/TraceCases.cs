using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;

public static class TraceCases
{
    private sealed class ModError : Exception { }

    public static void Main(string[] args)
    {
        if (args is ["set"]) { SetTrace(); return; }
        if (args is ["tasks"]) { TaskTrace(); return; }
        if (args is ["rethrow"]) { NestedRethrow(); return; }
        Run();
    }

    public static void Run()
    {
        Test(new InvalidOperationException());
        Test(new ModError());
        var fresh = new ModError();
        var dispatch = ExceptionDispatchInfo.Capture(fresh);
        Console.WriteLine("fresh=" + (fresh.StackTrace == null && ReferenceEquals(fresh, dispatch.SourceException)));
        Replay(dispatch);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Escape()
    {
#line 405 "WaveRules.cs"
        throw new InvalidOperationException("wave failed");
#line default
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void SpendBudget()
    {
#line 512 "BudgetRules.cs"
        while (true) { }
#line default
    }

    public static void TaskTrace()
    {
        foreach (Exception error in new Exception[] { new InvalidOperationException(), new ModError() })
        {
            try { Explode(error); }
            catch (Exception caught)
            {
                var task = Task.FromException(caught);
                Reset(caught);
                ReadFault(task, caught);
                Reset(caught);
                ReadFault(task, caught);
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReadFault(Task task, Exception original)
    {
        try { task.GetAwaiter().GetResult(); }
        catch (Exception caught)
        {
            Console.WriteLine("task=" + Frames(caught) + "/" + ReferenceEquals(caught, original));
        }
    }

    public static void NestedRethrow()
    {
        try { Forward(); }
        catch (Exception caught)
        {
            Console.WriteLine("rethrow=" + Frames(caught));
            var saved = ExceptionDispatchInfo.Capture(caught);
            Reset(caught);
            try { saved.Throw(); }
            catch (Exception replayed)
            {
                Console.WriteLine("marker=" + replayed.StackTrace!.Contains("---") + "/" + new StackTrace(replayed).ToString().Contains("---"));
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Forward()
    {
        try { Escape(); }
        catch (InvalidOperationException) { throw; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Test(Exception error)
    {
        ExceptionDispatchInfo? inFilter = null;
        try { Explode(error); }
        catch (Exception ex) when (Inspect(ex, out inFilter)) { }
        catch (Exception ex)
        {
            Console.WriteLine("caught=" + Frames(ex));
            var captured = ExceptionDispatchInfo.Capture(ex);
            Console.WriteLine("same=" + ReferenceEquals(error, captured.SourceException));
            Reset(ex);
            Replay(captured);
            Replay(captured);
            Replay(inFilter!);
            RethrowStatic(ex);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Explode(Exception error)
    {
        throw error;
    }

    private static bool Inspect(Exception error, out ExceptionDispatchInfo dispatch)
    {
        Console.WriteLine("filter=" + Frames(error));
        dispatch = ExceptionDispatchInfo.Capture(error);
        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Reset(Exception error)
    {
        try { throw error; }
        catch (Exception caught) { Console.WriteLine("reset=" + Frames(caught)); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Replay(ExceptionDispatchInfo dispatch)
    {
        try { dispatch.Throw(); }
        catch (Exception caught)
        {
            Console.WriteLine("replay=" + Frames(caught) + "/" + ReferenceEquals(caught, dispatch.SourceException));
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RethrowStatic(Exception error)
    {
        try { ExceptionDispatchInfo.Throw(error); }
        catch (Exception caught) { Console.WriteLine("static=" + Frames(caught)); }
    }

    public static void SetTrace()
    {
        var error = new ModError();
        Console.WriteLine("remote-identity=" + ReferenceEquals(error, ExceptionDispatchInfo.SetRemoteStackTrace(error, "remote-position")));
        Console.WriteLine("remote=" + error.StackTrace!.Contains("remote-position") + "/" + Frames(error));
        try { ExceptionDispatchInfo.SetCurrentStackTrace(error); }
        catch (InvalidOperationException) { Console.WriteLine("duplicate-current"); }
        try { throw error; }
        catch (Exception caught) { Console.WriteLine("remote-thrown=" + caught.StackTrace!.Contains("remote-position") + "/" + Frames(caught)); }
        try { ExceptionDispatchInfo.SetRemoteStackTrace(error, "next"); }
        catch (InvalidOperationException) { Console.WriteLine("duplicate-remote"); }

        var current = new Exception();
        Console.WriteLine("current-identity=" + ReferenceEquals(current, ExceptionDispatchInfo.SetCurrentStackTrace(current)));
        Console.WriteLine("current=" + current.StackTrace!.Contains(nameof(SetTrace)) + "/" + Frames(current));
        try { ExceptionDispatchInfo.SetCurrentStackTrace(null!); }
        catch (ArgumentNullException ex) { Console.WriteLine("null-current=" + ex.ParamName); }
        try { ExceptionDispatchInfo.SetRemoteStackTrace(new Exception(), null!); }
        catch (ArgumentNullException ex) { Console.WriteLine("null-remote=" + ex.ParamName); }
    }

    private static string Frames(Exception error)
    {
        string result = "";
        foreach (var frame in new StackTrace(error, true).GetFrames())
        {
            var method = frame.GetMethod();
            if (method?.DeclaringType != typeof(TraceCases))
            {
                continue;
            }

            if (result.Length != 0)
            {
                result += ",";
            }

            result += method.Name;
        }
        return result;
    }
}
