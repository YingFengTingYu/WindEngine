using System;
using Microsoft.Dynamic.Test;

public static class DlrInterpreterCases
{
    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(PopTest) when Type.GetType("Mono.Runtime") != null:
                Console.WriteLine("SKIP Mono");
                return;
            case nameof(PopTest): PopTest(); return;
            case nameof(RunTests): RunTests(); return;
            case nameof(IronPython2_Gh563): IronPython2_Gh563(); return;
            default: throw new ArgumentException("Unknown DLR test.", nameof(args));
        }
    }

    public static void PopTest()
    {
        new InterpreterTest().PopTest();
        Console.WriteLine("PASS InterpreterTest.PopTest");
    }

    public static void RunTests()
    {
        LightExceptionTests.RunTests();
        Console.WriteLine();
        Console.WriteLine("PASS LightExceptionTests.RunTests");
    }

    public static void IronPython2_Gh563()
    {
        LightExceptionTests.IronPython2_Gh563();
        Console.WriteLine("PASS LightExceptionTests.IronPython2_Gh563");
    }
}
