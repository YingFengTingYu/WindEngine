using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

public static class SignalRules
{
    private sealed class Award(int points) { public int Points = points; }
    private sealed class RuleException : Exception;
    private static readonly Award StartupAward = new(6);
    private static class BrokenRule
    {
        static BrokenRule() => RawSignals.Raise(StartupAward);
        public static void Start() { }
    }

    public static void Main(string[] args) => typeof(SignalRules).GetMethod(args[0])!.Invoke(null, null);

    public static void CatchAndScore()
    {
        var coin = new Award(7);
        int score = 30;
        try { RawSignals.Raise(coin); }
        catch (RuntimeWrappedException error)
        {
            Console.WriteLine(ReferenceEquals(error.WrappedException, coin));
            score += ((Award)error.WrappedException).Points;
        }
        Console.WriteLine(score);
        Console.WriteLine(ReferenceEquals(coin, RawSignals.CatchObject(() => RawSignals.Raise(coin))));
        Console.WriteLine(LegacyRules.Classify(() => RawSignals.Raise(coin)));
    }

    public static void FilterAndRethrow()
    {
        object token = new Award(5);
        object? original = null;
        RuntimeWrappedException? inspected = null;
        try
        {
            RawSignals.FilterAndRethrow(() =>
            {
                try { RawSignals.Raise(token); }
                finally { Console.WriteLine("cleanup"); }
            }, value =>
            {
                original = value;
                Console.WriteLine("raw " + ReferenceEquals(token, value));
                return true;
            });
        }
        catch (RuntimeWrappedException error) when (Inspect(error, token, out inspected))
        {
            Console.WriteLine(ReferenceEquals(original, error.WrappedException));
            Console.WriteLine(ReferenceEquals(inspected, error));
        }
    }

    private static bool Inspect(RuntimeWrappedException error, object token, out RuntimeWrappedException inspected)
    {
        Console.WriteLine("wrapped " + ReferenceEquals(token, error.WrappedException));
        inspected = error;
        return true;
    }

    public static void ExplicitWrapper()
    {
        object token = new Award(9);
        var wrapper = new RuntimeWrappedException(token);
        Console.WriteLine(ReferenceEquals(wrapper.WrappedException, token));
        ProbeFilter(wrapper);
        object first = RawSignals.CatchObject(() => throw wrapper);
        Console.WriteLine(first.GetType().FullName);
        Console.WriteLine(ReferenceEquals(first, token));
        Console.WriteLine(LegacyRules.Classify(() => throw wrapper));
        try { throw wrapper; }
        catch (RuntimeWrappedException seen) { Console.WriteLine(ReferenceEquals(seen, wrapper)); }
        Console.WriteLine(new RuntimeWrappedException(null!).WrappedException == null);
        RawSignals.CatchObject(() => RawSignals.Raise(token));
        ProbeFilter(wrapper);
        object next = RawSignals.CatchObject(() => throw wrapper);
        Console.WriteLine(next.GetType().FullName);
        Console.WriteLine(ReferenceEquals(next, token));
    }

    private static void ProbeFilter(RuntimeWrappedException wrapper)
    {
        try { RawSignals.FilterAndRethrow(() => throw wrapper, seen => { Console.WriteLine("filter " + seen.GetType().Name); return false; }); }
        catch (RuntimeWrappedException seen) { Console.WriteLine(ReferenceEquals(seen, wrapper)); }
    }

    public static void ReflectionAndDispatch()
    {
        object token = new Award(12);
        var method = typeof(RawSignals).GetMethod(nameof(RawSignals.Raise))!;
        try { method.Invoke(null, new[] { token }); }
        catch (TargetInvocationException error)
        {
            var wrapped = (RuntimeWrappedException)error.InnerException!;
            Console.WriteLine(ReferenceEquals(wrapped.WrappedException, token));
            var dispatch = ExceptionDispatchInfo.Capture(wrapped);
            Console.WriteLine(ReferenceEquals(RawSignals.CatchObject(dispatch.Throw), token));
            try { dispatch.Throw(); }
            catch (RuntimeWrappedException again) { Console.WriteLine(ReferenceEquals(wrapped, again)); }
        }
    }

    public static void OrdinaryExceptions()
    {
        var error = new RuleException();
        Console.WriteLine(ReferenceEquals(error, RawSignals.CatchObject(() => RawSignals.Raise(error))));
        Console.WriteLine(LegacyRules.Classify(() => RawSignals.Raise(error)));
        try { RawSignals.Raise(error); }
        catch (RuleException caught) { Console.WriteLine(ReferenceEquals(caught, error)); }
        try { RawSignals.Raise(null!); }
        catch (NullReferenceException) { Console.WriteLine("null"); }
    }

    public static void TypedCatches()
    {
        Console.WriteLine(RawSignals.TypedCatch("cancel"));
        Console.WriteLine(RawSignals.TypedCatch(new RuleException()));
        Console.WriteLine(RawSignals.TypedCatch(17));
        Console.WriteLine(RawSignals.TypedCatch(null!));
    }

    public static void DeclinedFilter()
    {
        object token = new Award(4);
        try
        {
            RawSignals.FilterAndRethrow(() =>
            {
                try { RawSignals.Raise(token); }
                finally { Console.WriteLine("cleanup"); }
            }, value =>
            {
                Console.WriteLine("decline " + ReferenceEquals(token, value));
                throw new RuleException();
            });
        }
        catch (RuntimeWrappedException error) when (Inspect(error, token, out _))
        {
            Console.WriteLine("caught " + ReferenceEquals(token, error.WrappedException));
        }
    }

    public static void BoundaryAndIdentity()
    {
        RuntimeWrappedException? previous = null;
        for (int i = 0; i < 2; i++)
        {
            try { RawSignals.Raise(StartupAward); }
            catch (RuntimeWrappedException caught)
            {
                Console.WriteLine(ReferenceEquals(caught.WrappedException, StartupAward));
                Console.WriteLine(ReferenceEquals(caught, previous));
                previous = caught;
            }
        }
        for (int i = 0; i < 2; i++)
        {
            try { BrokenRule.Start(); }
            catch (TypeInitializationException error)
            {
                var wrapped = (RuntimeWrappedException)error.InnerException!;
                Console.WriteLine(ReferenceEquals(wrapped.WrappedException, StartupAward));
                Console.WriteLine(ReferenceEquals(wrapped, previous));
                previous = wrapped;
            }
        }
    }

    public static void BoxedPayload()
    {
        object points = 41;
        try { RawSignals.Raise(points); }
        catch (Exception error)
        {
            Console.WriteLine(error.GetType().FullName);
            var wrapped = (RuntimeWrappedException)error;
            Console.WriteLine(ReferenceEquals(wrapped.WrappedException, points));
            Console.WriteLine((int)wrapped.WrappedException + 1);
        }
        Console.WriteLine(ReferenceEquals(RawSignals.CatchObject(() => RawSignals.Raise(points)), points));
    }
}
