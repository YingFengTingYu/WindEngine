using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.Tasks.Sources;

public static class AsyncStreams
{
    private static int closed;

    private static async IAsyncEnumerable<int> Rewards(Task gate, [EnumeratorCancellation] CancellationToken token = default)
    {
        try
        {
            yield return 7;
            await gate;
            token.ThrowIfCancellationRequested();
            yield return 13;
        }
        finally
        {
            await Task.Yield();
            closed++;
        }
    }

    public static void ImmediateAndDeferred()
    {
        closed = 0;
        var gate = new TaskCompletionSource<bool>();
        var rows = Rewards(gate.Task).GetAsyncEnumerator();
        Require(rows.MoveNextAsync().Result && rows.Current == 7);
        var move = rows.MoveNextAsync();
        Require(!move.IsCompleted);
        Task<bool> next = move.AsTask();
        gate.SetResult(true);
        Require(next.GetAwaiter().GetResult() && rows.Current == 13);
        Require(!rows.MoveNextAsync().AsTask().GetAwaiter().GetResult() && closed == 1);
        rows.DisposeAsync().GetAwaiter().GetResult();
        Console.WriteLine(closed);
    }

    public static void EarlyDispose()
    {
        closed = 0;
        var stream = Rewards(Task.CompletedTask);
        for (int i = 0; i < 2; i++)
        {
            var rows = stream.GetAsyncEnumerator();
            Require(rows.MoveNextAsync().Result && rows.Current == 7);
            rows.DisposeAsync().AsTask().GetAwaiter().GetResult();
            Require(!rows.MoveNextAsync().Result);
        }
        Console.WriteLine(closed);
    }

    public static void Cancellation()
    {
        closed = 0;
        var gate = new TaskCompletionSource<bool>();
        using var source = new CancellationTokenSource();
        var rows = Rewards(gate.Task).GetAsyncEnumerator(source.Token);
        Require(rows.MoveNextAsync().Result);
        var pending = rows.MoveNextAsync().AsTask();
        source.Cancel();
        gate.SetResult(true);
        try { pending.GetAwaiter().GetResult(); throw new InvalidOperationException("Expected cancellation."); }
        catch (OperationCanceledException ex) { Require(ex.CancellationToken == source.Token); }
        Require(pending.IsCanceled && closed == 1);
        Console.WriteLine(closed);
    }

    public static void ConsumeGuestIterator()
    {
        closed = 0;
        Console.WriteLine(Consume().GetAwaiter().GetResult());
        Require(closed == 1);
    }

    private static async Task<int> Consume()
    {
        int total = 0;
        await foreach (var reward in Rewards(Task.CompletedTask)) total += reward;
        return total;
    }

    private sealed class ScoreSource : IValueTaskSource<int>
    {
        public ManualResetValueTaskSourceCore<int> Core;
        public int Calls;
        public ValueTaskSourceOnCompletedFlags Flags;
        public int GetResult(short token) { Calls++; return Core.GetResult(token); }
        public ValueTaskSourceStatus GetStatus(short token) => Core.GetStatus(token);
        public void OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags)
        {
            Flags = flags;
            Core.OnCompleted(continuation, state, token, flags);
        }
    }

    public static void SourceVersions()
    {
        var scores = new ScoreSource();
        scores.Core.Reset();
        var first = new ValueTask<int>(scores, scores.Core.Version);
        Require(!first.IsCompleted);
        var pending = first.AsTask();
        Require(scores.Flags == ValueTaskSourceOnCompletedFlags.None && scores.Calls == 0);
        scores.Core.SetResult(37);
        Require(pending.GetAwaiter().GetResult() == 37 && scores.Calls == 1);
        Require(first.Result == 37 && scores.Calls == 2);
        scores.Core.Reset();
        try { _ = first.Result; throw new Exception("Expected stale token rejection."); }
        catch (InvalidOperationException) { }
        var second = new ValueTask<int>(scores, scores.Core.Version);
        var error = new ArgumentException("score");
        scores.Core.SetException(error);
        Require(second.IsFaulted && !second.IsCanceled && !second.IsCompletedSuccessfully);
        try { _ = second.Result; throw new Exception("Expected source error."); }
        catch (ArgumentException ex) { Require(ReferenceEquals(error, ex)); }
        Console.WriteLine(scores.Calls);
    }

    private static void Require(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Unexpected async stream state.");
    }

    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(ImmediateAndDeferred): ImmediateAndDeferred(); break;
            case nameof(EarlyDispose): EarlyDispose(); break;
            case nameof(Cancellation): Cancellation(); break;
            case nameof(ConsumeGuestIterator): ConsumeGuestIterator(); break;
            case nameof(SourceVersions): SourceVersions(); break;
            default: throw new ArgumentException(args[0]);
        }
    }
}
