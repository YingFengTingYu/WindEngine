using System.Collections;

public static partial class ValidatedCases
{
    public static void LanguageBitArrayFlow()
    {
        var beforeLoop = new BitArray(65);
        beforeLoop.Set(0, true);
        beforeLoop.Set(64, true);
        var afterLoop = new BitArray(beforeLoop);
        afterLoop[64] = false;
        afterLoop[32] = true;

        var assignments = new BitArray(65, true);
        var combined = assignments.And(afterLoop);
        Console.WriteLine($"joined={ReferenceEquals(combined, assignments)}/{combined.Length}/{combined.Get(0)}/{combined[32]}/{combined.Get(64)}");
        Console.WriteLine($"copies={beforeLoop.Get(32)}/{beforeLoop[64]}/{afterLoop.Get(32)}/{afterLoop[64]}");
        Console.WriteLine($"boundary={combined.Get(31)}/{combined.Get(33)}/{new BitArray(0).Length}");

        ReportFailure("length", () => _ = new BitArray(-1));
        ReportFailure("get", () => _ = beforeLoop.Get(65));
        ReportFailure("set", () => beforeLoop.Set(-1, false));
        ReportFailure("mismatched", () => assignments.And(new BitArray(64)));
        ReportFailure("null", () => assignments.And(null!));
        Console.WriteLine($"preserved={assignments[0]}/{assignments[32]}/{assignments[64]}");

        assignments.SetAll(false);
        beforeLoop.SetAll(true);
        var union = assignments.Or(afterLoop);
        Console.WriteLine($"all={beforeLoop[0]}/{beforeLoop[63]}/{beforeLoop[64]}");
        Console.WriteLine($"union={ReferenceEquals(union, assignments)}/{union[32]}/{union[64]}");
        ReportFailure("union-mismatched", () => assignments.Or(new BitArray(64)));
        ReportFailure("union-null", () => assignments.Or(null!));
    }
}
