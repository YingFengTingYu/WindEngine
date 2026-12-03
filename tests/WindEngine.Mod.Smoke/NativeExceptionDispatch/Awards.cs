using System.IO;
using WindEngine.Mod;

public static class Awards
{
    private const int NegativeProbe = -601;
    private const int DiagnosticStart = -1000;
    private const string NegativeAssertion = "NATIVE_EXCEPTION_DISPATCH_ASSERTION NEGATIVE_CONTROL";
    private static string diagnostic = "";

    [ModImport("bonus")]
    private static int Bonus() => throw new NotSupportedException();

    [ModCallback("score.award.v1")]
    public static int Award(int points)
    {
        // The browser's integer-only RunSemantics export can read the guest diagnostic.
        if (points == NegativeProbe)
        {
            try { VerifyTraces(reject: true); }
            catch (InvalidOperationException error) when (error.Message.StartsWith(NegativeAssertion))
            {
                diagnostic = error.Message;
                return diagnostic.Length;
            }
            return 0;
        }
        if (points <= DiagnosticStart)
        {
            var index = DiagnosticStart - points;
            return index < diagnostic.Length ? diagnostic[index] : 0;
        }

        // The isolated replacement Lua hook returns a negative score to select the control.
        var score = Convert.ToInt32(ModApi.Proceed());
        VerifyTraces(reject: score < 0);
        return score + 3 + Bonus();
    }

    private static void VerifyTraces(bool reject)
    {
        var dispatch = Capture(TraceCases.Run);
        var task = Capture(TraceCases.TaskTrace);
        var rethrow = Capture(TraceCases.NestedRethrow);
        var setTrace = Capture(TraceCases.SetTrace);

        Check("Run", dispatch, DispatchExpected);
        Check("TaskTrace", task, TaskExpected);
        Check("NestedRethrow", rethrow, RethrowExpected);
        Check("SetTrace", setTrace, SetTraceExpected);

        if (reject)
        {
            var wrongFilter = DispatchExpected.Replace("filter=Explode,Test", "filter=Reset");
            Check("NEGATIVE_CONTROL", dispatch, wrongFilter,
                "TaskTrace:\n" + task + "NestedRethrow:\n" + rethrow + "SetTrace:\n" + setTrace);
        }
    }

    private static string Capture(Action probe)
    {
        var output = Console.Out;
        using var observations = new StringWriter { NewLine = "\n" };
        Console.SetOut(observations);
        try
        {
            probe();
            return observations.ToString();
        }
        finally
        {
            Console.SetOut(output);
        }
    }

    private static void Check(string test, string actual, string expected, string remainingObservations = "")
    {
        if (actual != expected + "\n")
        {
            throw new InvalidOperationException("NATIVE_EXCEPTION_DISPATCH_ASSERTION " + test +
                "\nExpected:\n" + expected + "\nActual:\n" + actual + remainingObservations);
        }
    }

    private const string DispatchExpected = """
        filter=Explode,Test
        caught=Explode,Test
        same=True
        reset=Reset
        replay=Explode,Test,Replay/True
        replay=Explode,Test,Replay/True
        replay=Explode,Test,Replay/True
        static=Explode,Test,Replay,RethrowStatic
        filter=Explode,Test
        caught=Explode,Test
        same=True
        reset=Reset
        replay=Explode,Test,Replay/True
        replay=Explode,Test,Replay/True
        replay=Explode,Test,Replay/True
        static=Explode,Test,Replay,RethrowStatic
        fresh=True
        replay=Replay/True
        """;

    private const string TaskExpected = """
        reset=Reset
        task=Explode,TaskTrace,ReadFault/True
        reset=Reset
        task=Explode,TaskTrace,ReadFault/True
        reset=Reset
        task=Explode,TaskTrace,ReadFault/True
        reset=Reset
        task=Explode,TaskTrace,ReadFault/True
        """;

    private const string RethrowExpected = """
        rethrow=Escape,Forward,NestedRethrow
        reset=Reset
        marker=True/True
        """;

    private const string SetTraceExpected = """
        remote-identity=True
        remote=True/
        duplicate-current
        remote-thrown=True/SetTrace
        duplicate-remote
        current-identity=True
        current=True/
        null-current=source
        null-remote=stackTrace
        """;
}
