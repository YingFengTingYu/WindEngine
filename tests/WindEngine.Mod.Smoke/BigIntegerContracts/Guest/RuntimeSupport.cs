using System;
using System.Diagnostics;

public static class RuntimeSupport
{
    public static void Switches()
    {
        const string seed = "Game.Seeded";
        const string local = "Game.Changed";
        Console.WriteLine(AppContext.TryGetSwitch(seed, out bool value) && value);
        Console.WriteLine(!AppContext.TryGetSwitch(local, out value) && !value);
        AppContext.SetSwitch(seed, false);
        AppContext.SetSwitch(local, true);
        Console.WriteLine(AppContext.TryGetSwitch(seed, out value) && !value);
        Console.WriteLine(AppContext.TryGetSwitch(local, out value) && value);
        Console.WriteLine(!AppContext.TryGetSwitch("game.changed", out _));
        try { AppContext.TryGetSwitch(null!, out _); }
        catch (ArgumentNullException e) { Console.WriteLine(e.ParamName); }
        try { AppContext.SetSwitch("", true); }
        catch (ArgumentException e) { Console.WriteLine(e.ParamName); }
    }

    public static void ExceptionType()
    {
        var cause = new InvalidOperationException("reason");
        try { throw new UnreachableException("unreachable", cause); }
        catch (UnreachableException e)
        {
            Console.WriteLine(e.Message);
            Console.WriteLine(ReferenceEquals(e.InnerException, cause));
            Console.WriteLine(e.GetType() == typeof(UnreachableException));
        }
    }
}
