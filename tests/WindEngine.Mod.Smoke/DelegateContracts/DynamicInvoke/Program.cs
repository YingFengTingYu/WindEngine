using System.Reflection;

public static class RuntimeCallbacks
{
    private enum Tile : byte { Grass = 1, Water = 2 }
    private enum Terrain { Grass = 1, Water = 2 }
    private delegate int Update(ref int score, out Tile tile);
    private delegate void Mark(ref Tile tile);
    private delegate Tile Paint(Tile tile);
    private delegate int? Bonus(ref int? score);
    private delegate int OptionalScore(int score = 7);
    private delegate ref int ScoreSlot();
    private delegate void Calendar(ref DayOfWeek day);
    private delegate T Adjust<T>(T value);
    private delegate int Advance(ref Counter counter, int amount);
    private delegate int AdjustCounter(ref Counter counter);
    private delegate void ReplaceUnit(ref object value);
    private delegate int ReadTiles(Span<int> tiles);
    private delegate Span<int> GetTiles();

    private class Unit
    {
        public virtual string Choose(string terrain) => "unit/" + terrain;
    }

    private sealed class Rider : Unit
    {
        public override string Choose(string terrain) => "rider/" + terrain;
    }

    private sealed class RuleError : Exception;

    private struct Counter
    {
        public int Total;
        public int Increment(int amount) => Total += amount;
    }

    private static int lastScore = 12;
    private static int calls;
    private static readonly RuleError failure = new();

    public static void Main() => Run();

    public static void Run()
    {
        Delegate announce = (Action)(() => calls++);
        Console.WriteLine("zero=" + (announce.DynamicInvoke(null) == null) + "/" + calls);
        ReportError("zero-extra", announce, [1]);

        Delegate points = (Func<long, long>)(score => score + 1);
        Console.WriteLine("widen=" + points.DynamicInvoke((byte)5));
        Console.WriteLine("null-value=" + points.DynamicInvoke([null]));
        ReportError("null-list", points, null);
        ReportError("wrong-type", points, ["5"]);
        ReportError("narrow", (Func<int, int>)ReadScore, [7L]);

        Update updates = FirstUpdate;
        updates += LastUpdate;
        object?[] change = [3, null];
        var result = updates.DynamicInvoke(change);
        Console.WriteLine("multicast=" + result + "/" + change[0] + "/" + (change[1] is Tile.Water));
        ReportError("ref-exact", updates, [(short)3, null]);
        ReportError("out-exact", updates, [3, "grass"]);

        object?[] failing = [3, Tile.Grass];
        Update interrupted = FirstUpdate;
        interrupted += FailUpdate;
        interrupted += UnreachableUpdate;
        try { interrupted.DynamicInvoke(failing); }
        catch (TargetInvocationException error) when (error.InnerException is RuleError)
        {
            Console.WriteLine("failed-update=" + ReferenceEquals(error.InnerException, failure) + "/" + failing[0] +
                "/" + (failing[1] is Tile.Grass) + "/" + calls);
        }

        Delegate paint = (Paint)(tile => tile);
        Console.WriteLine("enum=" + (paint.DynamicInvoke(Tile.Water) is Tile.Water) + "/" +
            (paint.DynamicInvoke((byte)2) is Tile.Water));
        ReportError("enum-narrow", paint, [2]);
        Delegate terrain = (Func<Terrain, Terrain>)(kind => kind);
        Console.WriteLine("enum-widen=" + (terrain.DynamicInvoke((byte)2) is Terrain.Water) + "/" +
            (terrain.DynamicInvoke(Tile.Water) is Terrain.Water) + "/" + points.DynamicInvoke(Tile.Water));
        Delegate mark = (Mark)((ref Tile tile) => tile = Tile.Water);
        object?[] markArguments = [Tile.Grass];
        mark.DynamicInvoke(markArguments);
        Console.WriteLine("ref-enum=" + (markArguments[0] is Tile.Water));
        ReportError("ref-enum-exact", mark, [(byte)1]);
        Calendar calendar = NextDay;
        object?[] dayArguments = [DayOfWeek.Monday];
        calendar.DynamicInvoke(dayArguments);
        DayOfWeek weekday = DayOfWeek.Monday;
        calendar(ref weekday);
        Console.WriteLine("framework-enum=" + (dayArguments[0] is DayOfWeek.Tuesday) + "/" + (weekday == DayOfWeek.Tuesday));
        ReportError("framework-ref-enum-exact", calendar, [1]);

        Delegate bonus = (Bonus)((ref int? score) => { score ??= 4; return score++; });
        object?[] bonusArguments = [null];
        Console.WriteLine("nullable-empty=" + bonus.DynamicInvoke(bonusArguments) + "/" + bonusArguments[0]);
        Console.WriteLine("nullable-boxed=" + bonus.DynamicInvoke(bonusArguments) + "/" + bonusArguments[0]);
        ReportError("nullable-exact", bonus, [(short)4]);

        Delegate optional = (OptionalScore)ReadScore;
        object?[] omitted = [Type.Missing];
        Console.WriteLine("default=" + optional.DynamicInvoke(omitted) + "/" + omitted[0]);
        OptionalScore reentrant = score => { omitted[0] = 20; return score; };
        omitted[0] = Type.Missing;
        Console.WriteLine("default-reentrant=" + reentrant.DynamicInvoke(omitted) + "/" + omitted[0]);
        ReportError("missing-required", points, [Type.Missing]);
        Delegate slot = (ScoreSlot)GetScoreSlot;
        var snapshot = slot.DynamicInvoke(null);
        lastScore++;
        Console.WriteLine("ref-return=" + snapshot + "/" + lastScore);
        ReportError("null-ref-return", (ScoreSlot)GetNullScoreSlot, null);
        Delegate adjust = (Adjust<int>)(score => score * 2);
        Console.WriteLine("generic-delegate=" + adjust.DynamicInvoke((byte)5));

        Delegate replace = (ReplaceUnit)((ref object value) => value = new object());
        ReportError("covariant-array", replace, new Unit[] { new() });
        ReportError("ref-like-argument", (ReadTiles)(tiles => tiles.Length), [null]);
        ReportError("ref-like-return", (GetTiles)(() => Span<int>.Empty), null);

        var open = typeof(Unit).GetMethod(nameof(Unit.Choose))!.CreateDelegate<Func<Unit, string, string>>();
        var rider = new Rider();
        Console.WriteLine("open=" + open.DynamicInvoke(rider, "forest"));
        ReportError("open-null", open, [null, "forest"]);
        var step = typeof(Counter).GetMethod(nameof(Counter.Increment))!.CreateDelegate<Advance>();
        object?[] counter = [new Counter { Total = 7 }, 4];
        Console.WriteLine("open-struct=" + step.DynamicInvoke(counter) + "/" + ((Counter)counter[0]!).Total);
        CheckBoxedCounter();
        var closeMethod = typeof(RuntimeCallbacks).GetMethod(nameof(Format))!;
        var closed = Delegate.CreateDelegate(typeof(Func<string, string>), rider, closeMethod);
        Console.WriteLine("closed=" + closed.DynamicInvoke("lake"));

        var variance = typeof(RuntimeCallbacks).GetMethod(nameof(Reward), BindingFlags.NonPublic | BindingFlags.Static)!
            .CreateDelegate<Func<string, Unit>>();
        Console.WriteLine("variance=" + (variance.DynamicInvoke("win") is Rider));
        ReportError("variance-delegate-signature", variance, [new object()]);
    }

    private static int ReadScore(int score) => score;
    private static ref int GetScoreSlot() => ref lastScore;
    private static unsafe ref int GetNullScoreSlot() => ref *(int*)0;
    private static void NextDay(ref DayOfWeek day) => day++;
    public static string Format(object unit, string terrain) => ((Unit)unit).Choose(terrain);
    private static Rider Reward(object reason) => new();

    private static void CheckBoxedCounter()
    {
        object original = new Counter { Total = 7 };
        object?[] arguments = [original];
        Delegate adjust = (AdjustCounter)((ref Counter counter) => counter.Increment(4));
        Console.WriteLine("boxed-ref=" + adjust.DynamicInvoke(arguments) + "/" + ((Counter)arguments[0]!).Total +
            "/" + ((Counter)original).Total + "/" + ReferenceEquals(original, arguments[0]));

        Delegate fail = (AdjustCounter)((ref Counter counter) => { counter.Increment(4); throw failure; });
        arguments[0] = original;
        try { fail.DynamicInvoke(arguments); }
        catch (TargetInvocationException error) when (ReferenceEquals(error.InnerException, failure))
        {
            Console.WriteLine("boxed-ref-failed=" + ((Counter)arguments[0]!).Total + "/" + ReferenceEquals(original, arguments[0]));
        }
    }

    private static int FirstUpdate(ref int score, out Tile tile)
    {
        score += 2;
        tile = Tile.Water;
        return score;
    }

    private static int LastUpdate(ref int score, out Tile tile)
    {
        score *= 4;
        tile = Tile.Water;
        return score + 1;
    }

    private static int FailUpdate(ref int score, out Tile tile)
    {
        calls += score;
        score = -1;
        tile = Tile.Water;
        throw failure;
    }

    private static int UnreachableUpdate(ref int score, out Tile tile)
    {
        calls += 100;
        tile = Tile.Grass;
        return score;
    }

    private static void ReportError(string label, Delegate callback, object?[]? arguments)
    {
        try
        {
            callback.DynamicInvoke(arguments);
            Console.WriteLine(label + "=accepted");
        }
        catch (TargetParameterCountException) { Console.WriteLine(label + "=count"); }
        catch (ArgumentException) { Console.WriteLine(label + "=argument"); }
        catch (ArrayTypeMismatchException) { Console.WriteLine(label + "=array-type"); }
        catch (NotSupportedException) { Console.WriteLine(label + "=unsupported"); }
        catch (TargetInvocationException error)
        {
            Console.WriteLine(label + "=" + (error.InnerException is NullReferenceException ? "wrapped-null" : "wrapped"));
        }
    }
}
