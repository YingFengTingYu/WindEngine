using System.Threading.Channels;

public static class ChannelValueTasks
{
    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(PendingChannelRead): PendingChannelRead(); break;
            case nameof(PendingChannelWrite): PendingChannelWrite(); break;
            case nameof(PendingIteratorMove): PendingIteratorMove(); break;
            case nameof(PendingIteratorDispose): PendingIteratorDispose(); break;
            default: throw new ArgumentException(args[0]);
        }
    }

    public static void PendingChannelRead()
    {
        var queue = Channel.CreateUnbounded<int>();
        var read = queue.Reader.ReadAsync();
        Require(!read.IsCompleted);
        RequireInvalidOperation(() => _ = read.GetAwaiter().GetResult());
        RequireInvalidOperation(() => _ = read.Result);
        var task = read.AsTask();
        Require(!task.IsCompleted);
        RequireInvalidOperation(() => _ = read.AsTask());
        Require(queue.Writer.TryWrite(7));
        Require(task.GetAwaiter().GetResult() == 7);
        RequireInvalidOperation(() => _ = read.IsCompleted);
        RequireInvalidOperation(() => _ = read.GetAwaiter().GetResult());

        var secondRead = queue.Reader.ReadAsync();
        Require(!secondRead.IsCompleted && queue.Writer.TryWrite(13));
        Require(secondRead.GetAwaiter().GetResult() == 13);
        RequireInvalidOperation(() => _ = read.IsCompleted);
        Console.WriteLine("read: 7,13");
    }

    public static void PendingChannelWrite()
    {
        var queue = Channel.CreateBounded<int>(1);
        Require(queue.Writer.TryWrite(7));
        var write = queue.Writer.WriteAsync(13);
        Require(!write.IsCompleted);
        RequireInvalidOperation(() => write.GetAwaiter().GetResult());
        var task = write.AsTask();
        Require(!task.IsCompleted);
        RequireInvalidOperation(() => _ = write.AsTask());
        Require(queue.Reader.TryRead(out int previous) && previous == 7);
        task.GetAwaiter().GetResult();
        RequireInvalidOperation(() => _ = write.IsCompleted);
        RequireInvalidOperation(() => write.GetAwaiter().GetResult());
        Require(queue.Reader.TryRead(out int remaining) && remaining == 13);
        Console.WriteLine("write: 7,13");
    }

    public static void PendingIteratorMove()
    {
        var release = new TaskCompletionSource<bool>();
        var cleanup = new TaskCompletionSource<bool>();
        var iterator = ReadValues(release.Task, cleanup.Task).GetAsyncEnumerator();
        Require(iterator.MoveNextAsync().Result && iterator.Current == 7);
        var move = iterator.MoveNextAsync();
        Require(!move.IsCompleted);
        RequireInvalidOperation(() => _ = move.GetAwaiter().GetResult());
        RequireInvalidOperation(() => _ = move.Result);
        var task = move.AsTask();
        Require(!task.IsCompleted);
        RequireInvalidOperation(() => _ = move.AsTask());
        release.SetResult(true);
        Require(task.GetAwaiter().GetResult() && iterator.Current == 13);
        Require(move.IsCompletedSuccessfully);

        var finalMove = iterator.MoveNextAsync();
        Require(!finalMove.IsCompleted);
        RequireInvalidOperation(() => _ = move.IsCompleted);
        RequireInvalidOperation(() => _ = move.GetAwaiter().GetResult());
        var final = finalMove.AsTask();
        cleanup.SetResult(true);
        Require(!final.GetAwaiter().GetResult());
        iterator.DisposeAsync().GetAwaiter().GetResult();
        Console.WriteLine("move: 7,13");
    }

    public static void PendingIteratorDispose()
    {
        var release = new TaskCompletionSource<bool>();
        var cleanup = new TaskCompletionSource<bool>();
        var iterator = ReadValues(release.Task, cleanup.Task).GetAsyncEnumerator();
        Require(iterator.MoveNextAsync().Result && iterator.Current == 7);
        var move = iterator.MoveNextAsync();
        var moved = move.AsTask();
        release.SetResult(true);
        Require(moved.GetAwaiter().GetResult() && iterator.Current == 13);
        Require(move.IsCompletedSuccessfully);

        var dispose = iterator.DisposeAsync();
        Require(!dispose.IsCompleted);
        RequireInvalidOperation(() => _ = move.IsCompleted);
        RequireInvalidOperation(() => dispose.GetAwaiter().GetResult());
        var disposed = dispose.AsTask();
        Require(!disposed.IsCompleted);
        RequireInvalidOperation(() => _ = dispose.AsTask());
        cleanup.SetResult(true);
        disposed.GetAwaiter().GetResult();
        Require(dispose.IsCompletedSuccessfully && !iterator.MoveNextAsync().Result);
        Console.WriteLine("dispose: 13");
    }

    private static async IAsyncEnumerable<int> ReadValues(Task release, Task cleanup)
    {
        try
        {
            yield return 7;
            await release;
            yield return 13;
        }
        finally
        {
            await cleanup;
        }
    }

    private static void RequireInvalidOperation(Action action)
    {
        try
        {
            action();
        }
        catch (InvalidOperationException)
        {
            return;
        }
        throw new ApplicationException("Expected InvalidOperationException.");
    }

    private static void Require(bool condition)
    {
        if (!condition)
        {
            throw new ApplicationException("Unexpected ValueTask state.");
        }
    }
}
