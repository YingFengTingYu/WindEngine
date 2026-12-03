using System.Threading.Tasks.Sources;

public static class ValueTaskContracts
{
    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(Factories): Factories(); break;
            case nameof(Preserve): Preserve(); break;
            case nameof(SourceCopies): SourceCopies(); break;
            case nameof(AwaitFlags): AwaitFlags(); break;
            default: throw new ArgumentException("Expected a ValueTask probe name.");
        }
    }

    public static void Factories()
    {
        ValueTask done = ValueTask.CompletedTask;
        Check(done.IsCompletedSuccessfully && ReferenceEquals(done.AsTask(), Task.CompletedTask));
        done.GetAwaiter().GetResult();
        Payload payload = new() { Score = 37 };
        ValueTask<Payload> result = ValueTask.FromResult(payload);
        payload.Score = 0;
        Check(result.IsCompletedSuccessfully && result.Result.Score == 37 && result.AsTask().Result.Score == 37);

        var failure = new InvalidOperationException("factory fault");
        var bad = ValueTask.FromException(failure);
        var badGeneric = ValueTask.FromException<int>(failure);
        Check(bad.IsFaulted && badGeneric.IsFaulted && !bad.IsCanceled && !badGeneric.IsCanceled);
        try { bad.GetAwaiter().GetResult(); throw new Exception("Factory operation succeeded."); }
        catch (InvalidOperationException error) { Check(ReferenceEquals(error, failure)); }
        try { _ = badGeneric.Result; throw new Exception("Generic factory operation succeeded."); }
        catch (InvalidOperationException error) { Check(ReferenceEquals(error, failure)); }

        using var source = new CancellationTokenSource();
        var token = source.Token;
        try { _ = ValueTask.FromCanceled(token); throw new Exception("An active token was accepted."); }
        catch (ArgumentOutOfRangeException error) { Check(error.ParamName == "cancellationToken"); }
        source.Cancel();
        var canceled = ValueTask.FromCanceled(token);
        var canceledGeneric = ValueTask.FromCanceled<int>(token);
        Check(canceled.IsCanceled && canceledGeneric.IsCanceled && !canceled.IsFaulted && !canceledGeneric.IsFaulted);
        try { canceled.GetAwaiter().GetResult(); throw new Exception("Canceled factory operation succeeded."); }
        catch (OperationCanceledException error) { Check(error.CancellationToken == token); }
        try { _ = canceledGeneric.Result; throw new Exception("Canceled generic factory operation succeeded."); }
        catch (OperationCanceledException error) { Check(error.CancellationToken == token); }
        Console.WriteLine("factories: 37, original fault, original token");
    }

    public static void Preserve()
    {
        Check(ValueTask.CompletedTask.Preserve().IsCompletedSuccessfully);
        var ready = ValueTask.FromResult(4).Preserve();
        Check(ready.Result == 4 && ready.Result == 4);

        var source = new TrackingSource();
        ValueTask<int> preserved = source.Generic.Preserve();
        Task<int> task = preserved.AsTask();
        Check(!task.IsCompleted && ReferenceEquals(task, preserved.AsTask()) && source.Flags == 0);
        source.SetResult(19);
        Check(task.GetAwaiter().GetResult() == 19 && preserved.Result == 19 && preserved.Result == 19 && source.Reads == 1);

        var completed = new TrackingSource();
        completed.SetResult(29);
        var copy = completed.Generic.Preserve();
        Check(copy.Result == 29 && copy.Result == 29 && completed.Reads == 1 && completed.Flags == -1);

        var voidSource = new TrackingSource();
        var preservedVoid = voidSource.NonGeneric.Preserve();
        Check(!preservedVoid.IsCompleted && voidSource.Flags == 0);
        voidSource.SetResult(0);
        preservedVoid.GetAwaiter().GetResult();
        preservedVoid.GetAwaiter().GetResult();
        Check(voidSource.Reads == 1);
        Console.WriteLine("preserved: 4,19,29, once per source");
    }

    public static void SourceCopies()
    {
        var source = new TrackingSource();
        var first = source.Generic;
        var copy = first;
        Check(!first.IsCompleted && !copy.IsCompleted);
        try { _ = copy.Result; throw new Exception("A pending source returned a result."); }
        catch (InvalidOperationException) { }
        source.SetResult(31);
        Check(first.IsCompletedSuccessfully && first.Result == 31 && copy.Result == 31 && source.Reads == 3);
        source.Reset();
        try { _ = copy.IsCompleted; throw new Exception("A stale token was accepted."); }
        catch (InvalidOperationException) { }
        source.SetResult(41);
        Check(source.Generic.Result == 41);

        ManualResetValueTaskSourceCore<Payload> original = default;
        var old = original.Version;
        original.SetResult(new Payload { Score = 51 });
        var snapshot = original;
        original.Reset();
        original.SetResult(new Payload { Score = 61 });
        Check(snapshot.Version == old && snapshot.GetResult(old).Score == 51 && original.GetResult(original.Version).Score == 61);
        Console.WriteLine("copies: 31,41,51,61");
    }

    public static void AwaitFlags()
    {
        var plain = new TrackingSource();
        var noContext = new TrackingSource();
        var context = new TrackingSource();
        var voidSource = new TrackingSource();
        var plainTask = AwaitPlain(plain.Generic);
        var noContextTask = AwaitConfigured(noContext.Generic, false);
        var contextTask = AwaitConfigured(context.Generic, true);
        var voidTask = AwaitVoid(voidSource.NonGeneric);
        Check(!plainTask.IsCompleted && !noContextTask.IsCompleted && !contextTask.IsCompleted && !voidTask.IsCompleted);

        plain.SetResult(5);
        noContext.SetResult(7);
        context.SetResult(11);
        voidSource.SetResult(0);
        Check(plainTask.GetAwaiter().GetResult() == 5 && noContextTask.GetAwaiter().GetResult() == 7 && contextTask.GetAwaiter().GetResult() == 11);
        voidTask.GetAwaiter().GetResult();

        var manual = new TrackingSource();
        var configured = new TrackingSource();
        int ran = 0;
        manual.Generic.GetAwaiter().OnCompleted(() => ran++);
        configured.Generic.ConfigureAwait(false).GetAwaiter().UnsafeOnCompleted(() => ran++);
        manual.SetResult(0);
        configured.SetResult(0);
        Check(ran == 2);
        Console.WriteLine(plain.Flags);
        Console.WriteLine(noContext.Flags);
        Console.WriteLine(context.Flags);
        Console.WriteLine(voidSource.Flags);
        Console.WriteLine(manual.Flags);
        Console.WriteLine(configured.Flags);
    }

    private static async Task<int> AwaitPlain(ValueTask<int> value) => await value;
    private static async Task<int> AwaitConfigured(ValueTask<int> value, bool context) => await value.ConfigureAwait(context);
    private static async Task AwaitVoid(ValueTask value) => await value.ConfigureAwait(false);

    private static void Check(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Unexpected ValueTask state.");
    }

    private struct Payload
    {
        internal int Score;
    }

    private sealed class TrackingSource : IValueTaskSource<int>, IValueTaskSource
    {
        private ManualResetValueTaskSourceCore<int> core;
        internal int Reads;
        internal int Flags = -1;
        internal ValueTask<int> Generic => new(this, core.Version);
        internal ValueTask NonGeneric => new(this, core.Version);
        internal void SetResult(int value) => core.SetResult(value);
        internal void Reset() => core.Reset();

        public ValueTaskSourceStatus GetStatus(short token) => core.GetStatus(token);

        public int GetResult(short token)
        {
            Reads++;
            return core.GetResult(token);
        }

        void IValueTaskSource.GetResult(short token) => _ = GetResult(token);

        public void OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags)
        {
            Flags = (int)flags;
            core.OnCompleted(continuation, state, token, flags);
        }
    }
}
