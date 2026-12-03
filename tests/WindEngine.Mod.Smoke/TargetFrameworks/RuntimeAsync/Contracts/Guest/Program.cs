if (Environment.Version.Major != 11)
{
    throw new InvalidOperationException($"Expected desktop CLR 11, got {Environment.Version}.");
}

if (RuntimeAsyncCases.Depth((int)DepthProbe.Recursion, Cases.RecursiveCalls) != Cases.RecursiveCalls ||
    RuntimeAsyncCases.Depth((int)DepthProbe.InlineContinuation, Cases.InlineContinuations) != Cases.InlineContinuations)
{
    throw new InvalidOperationException("Desktop CLR 11 did not complete both call-depth probes.");
}

foreach (var (scenario, expectedBegin, expectedObserve, completions) in Cases.All)
{
    int begin = RuntimeAsyncCases.Begin((int)scenario);
    if (begin != expectedBegin)
    {
        throw new InvalidOperationException($"{scenario}: CLR began with {begin}. Expected {expectedBegin}.");
    }

    for (int step = 0; step < completions; step++)
    {
        RuntimeAsyncCases.Complete((int)scenario);
    }

    string observe = RuntimeAsyncCases.Observe((int)scenario);
    if (observe != expectedObserve)
    {
        throw new InvalidOperationException($"{scenario}: CLR finished with {observe}. Expected {expectedObserve}.");
    }

    Console.WriteLine($"{scenario}|{begin}|{observe}");
}
