using System.Runtime.CompilerServices;
using WindEngine.Mod;

public static class AsyncCases
{
    private static int order;

    private static async Task<int> Add(int digit)
    {
        await Task.Yield();
        order = order * 10 + digit;
        await Task.Yield();
        return order;
    }

    private static async ValueTask<int> Nested()
    {
        var first = Add(1);
        var second = Add(2);
        return await first.ConfigureAwait(false) + await second + await new ValueTask<int>(3);
    }

    private static async Task Fault()
    {
        await Task.Yield();
        throw new InvalidOperationException("async fault");
    }

    private static async Task Spin()
    {
        for (; ; )
        {
            await Task.Yield();
        }
    }

    private static async ValueTask<int> Cancel()
    {
        await Task.Yield();
        throw new OperationCanceledException();
    }

    [ModCallback("task.contract")]
    public static int Run(int mode)
    {
        switch (mode)
        {
            case 0:
                var nested = Nested();
                if (nested.IsCompleted)
                {
                    throw new Exception("Yield ran inline.");
                }

                return nested.AsTask().GetAwaiter().GetResult();
            case 1:
                _ = Add(3);
                return order;
            case 2: return order;
            case 3:
                try { Fault().GetAwaiter().GetResult(); throw new Exception("Await lost its fault."); }
                catch (InvalidOperationException e) when (e.Message == "async fault") { return 3; }
            case 4:
                var promise = AsyncTaskMethodBuilder<int>.Create();
                return promise.Task.Result;
            case 5:
                _ = Spin();
                return order;
            case 6:
                Task.CompletedTask.GetAwaiter().OnCompleted(() => order = 42);
                return order;
            case 7:
                var canceled = Cancel().AsTask();
                try { canceled.Wait(); throw new Exception("Expected cancellation."); }
                catch (AggregateException ex) when (ex.InnerException is TaskCanceledException) { }
                var faulted = Task.FromException<int>(new OperationCanceledException());
                if (!canceled.IsCanceled || canceled.IsFaulted || canceled.Status != TaskStatus.Canceled || canceled.Exception != null ||
                    !faulted.IsFaulted || faulted.Status != TaskStatus.Faulted || faulted.Exception!.InnerException is not OperationCanceledException)
                {
                    throw new Exception("Incorrect terminal task state.");
                }

                return default(ValueTaskAwaiter<int>).GetResult();
            case 8:
                try { _ = default(TaskAwaiter<int>).IsCompleted; throw new Exception("Missing default task."); }
                catch (NullReferenceException) { return 8; }
            case 9: return InteropContracts.Varargs();
            case 10: return InteropContracts.Tokens();
            case 11: return InteropContracts.StackAndAddresses();
            case 12: return InterfaceContracts.Validate();
            case 13: return FormatterContracts.Validate();
            case 14: return BinaryWireContracts.ExceedWriteLimit();
            case 15: return BinaryWireContracts.ExceedReadLimit();
            default: throw new ArgumentOutOfRangeException(nameof(mode));
        }
    }

    // The negative-control adapter makes only this method reachable.
    public static int ExternalScheduler(int mode) => Task.Run(() => mode).Result;
}
