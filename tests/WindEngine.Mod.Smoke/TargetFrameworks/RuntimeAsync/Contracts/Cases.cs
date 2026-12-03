internal enum Scenario
{
    NestedValueTasks,
    FiltersAndFinally,
    AsynchronousFault,
    Cancellation,
    SynchronousSuccess,
    SynchronousFault,
    SafeAwaiter,
    CriticalAwaiter,
    PendingValueTask,
    CallbackIdentity,
    CompletedIdentity,
    SuccessfulCleanup,
    CancelingCleanup,
    SharedSource
}

internal sealed record Case(Scenario Scenario, int Begin, string Observe, int Completions = 1);

internal enum DepthProbe
{
    Recursion,
    InlineContinuation
}

internal static class Cases
{
    internal const int RecursiveCalls = 300;
    internal const int InlineContinuations = 200;

    internal static readonly Case[] All =
    [
        new(Scenario.NestedValueTasks, 1230, "123456:34"),
        new(Scenario.FiltersAndFinally, 1230, "12345678:31"),
        new(Scenario.AsynchronousFault, 10, "12:0"),
        new(Scenario.Cancellation, 10, "12:0"),
        new(Scenario.SynchronousSuccess, 121, "12:21"),
        new(Scenario.SynchronousFault, 121, "12:0"),
        new(Scenario.SafeAwaiter, 120, "123:29"),
        new(Scenario.CriticalAwaiter, 140, "145:41"),
        new(Scenario.PendingValueTask, 10, "12:34"),
        new(Scenario.CallbackIdentity, 10, "123:37", 2),
        new(Scenario.CompletedIdentity, 11, "1:5"),
        new(Scenario.SuccessfulCleanup, 10, "123456:0", 3),
        new(Scenario.CancelingCleanup, 10, "12345:0", 3),
        new(Scenario.SharedSource, 10, "12:39")
    ];
}
