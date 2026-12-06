using IronPython.Hosting;
using Microsoft.Scripting;
using Microsoft.Scripting.Runtime;

internal static class ScopeProbe
{
    internal static void StorageAccess()
    {
        var scope = new Scope();
        object backing = scope.Storage;
        var storage = (ScopeStorage)backing;
        storage.SetValue("score", false, 75);
        storage.SetValue("Score", false, 90);
        Console.WriteLine($"stored={storage.TryGetValue("score", false, out object exact)}/{(int)exact}");
        Console.WriteLine($"case={storage.TryGetValue("Score", false, out object another)}/{(int)another}");
        Console.WriteLine($"missing={storage.TryGetValue("other", false, out object missing)}/{missing is null}");
    }

    internal static void HostedVariables()
    {
        var runtime = Python.CreateRuntime();
        var scope = runtime.CreateScope();
        scope.SetVariable("score", 75);
        object boxed = scope.GetVariable("score");
        Console.WriteLine($"raw={boxed.GetType().Name}/{boxed}");
        Console.WriteLine($"typed={scope.GetVariable<int>("score")}");
        scope.SetVariable("score", "75 + 5");
        Console.WriteLine($"changed={scope.GetVariable<string>("score")}");
        try
        {
            _ = scope.GetVariable<int>("score");
        }
        catch (ArgumentTypeException error)
        {
            Console.WriteLine($"mismatch={error.GetType().Name}");
        }
    }

    internal static void NestedVariables()
    {
        var runtime = Python.CreateRuntime();
        var inner = new Scope();
        var scope = runtime.CreateScope(inner);
        scope.SetVariable("bonus", 15);
        object raw = scope.GetVariable("bonus");
        Console.WriteLine($"bound={raw}/{scope.GetVariable<int>("bonus")}");
        var storage = (ScopeStorage)(object)inner.Storage;
        storage.SetValue("bonus", false, 22);
        Console.WriteLine($"cached={scope.GetVariable<int>("bonus")}");
        Console.WriteLine($"missing={scope.TryGetVariable("absent", out object missing)}/{missing is null}");
    }

    internal static void ExceptionData()
    {
        Exception guest = new ScopeFailure();
        Exception framework = new InvalidOperationException();
        var data = guest.Data;
        data["score"] = 75;
        data.Add("pending", null);
        Console.WriteLine($"dictionary={ReferenceEquals(data, guest.Data)}/{data.Count}/{data.Contains("pending")}/{data["pending"] is null}");
        Console.WriteLine($"isolation={framework.Data["score"] is null}/{ReferenceEquals(framework.Data, guest.Data)}");
        try
        {
            throw guest;
        }
        catch (Exception error)
        {
            error.Data.Remove("pending");
            Console.WriteLine($"caught={ReferenceEquals(error, guest)}/{ReferenceEquals(error.Data, data)}/{error.Data["score"]}/{error.Data.Count}");
        }
        data.Clear();
        Console.WriteLine($"cleared={guest.Data.Count}");
    }

    private sealed class ScopeFailure : Exception;
}
