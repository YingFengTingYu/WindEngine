using System.Threading.Channels;

public static partial class ChannelReplay
{
    public static void Options()
    {
        var bounded = new BoundedChannelOptions(2);
        Check(bounded.Capacity == 2 && bounded.FullMode == BoundedChannelFullMode.Wait);
        Check(!bounded.SingleReader && !bounded.SingleWriter && !bounded.AllowSynchronousContinuations);
        bounded.Capacity = 3;
        bounded.FullMode = BoundedChannelFullMode.DropNewest;
        bounded.SingleReader = true;
        bounded.SingleWriter = true;
        bounded.AllowSynchronousContinuations = true;

        ChannelOptions options = bounded;
        Check(bounded.Capacity == 3 && bounded.FullMode == BoundedChannelFullMode.DropNewest);
        Check(options.SingleReader && options.SingleWriter && options.AllowSynchronousContinuations);
        var queue = Channel.CreateBounded<int>(bounded);
        bounded.Capacity = 1;
        bounded.FullMode = BoundedChannelFullMode.DropWrite;
        Check(queue.Writer.TryWrite(10) && queue.Writer.TryWrite(20) && queue.Writer.TryWrite(30) && queue.Writer.TryWrite(40));
        Check(queue.Reader.TryRead(out int first) && first == 10);
        Check(queue.Reader.TryRead(out int second) && second == 20);
        Check(queue.Reader.TryRead(out int last) && last == 40);
        Check(!queue.Reader.TryRead(out _));

        var unbounded = new UnboundedChannelOptions();
        Check(!unbounded.SingleReader && !unbounded.SingleWriter && !unbounded.AllowSynchronousContinuations);
        unbounded.SingleReader = true;
        unbounded.SingleWriter = true;
        unbounded.AllowSynchronousContinuations = true;
        Check(unbounded.SingleReader && unbounded.SingleWriter && unbounded.AllowSynchronousContinuations);
        var unboundedQueue = Channel.CreateUnbounded<int>(unbounded);
        Check(unboundedQueue.Writer.TryWrite(50) && unboundedQueue.Reader.TryRead(out int value) && value == 50);
        Console.WriteLine("options: 10,20,40; 50");
    }

    public static void InvalidOptions()
    {
        int rejected = 0;
        try { _ = new BoundedChannelOptions(-1); }
        catch (ArgumentOutOfRangeException) { rejected++; }
        try { _ = Channel.CreateBounded<int>(-1); }
        catch (ArgumentOutOfRangeException) { rejected++; }
        var options = new BoundedChannelOptions(2);
        try { options.Capacity = -1; }
        catch (ArgumentOutOfRangeException) { rejected++; }
        try { options.FullMode = (BoundedChannelFullMode)4; }
        catch (ArgumentOutOfRangeException) { rejected++; }
        try { _ = Channel.CreateBounded<int>(null!); }
        catch (ArgumentNullException) { rejected++; }
        try { _ = Channel.CreateUnbounded<int>(null!); }
        catch (ArgumentNullException) { rejected++; }
        Check(rejected == 6 && options.Capacity == 2 && options.FullMode == BoundedChannelFullMode.Wait);
        Console.WriteLine(rejected);
    }

    public static void EndpointsAndValues()
    {
        var queue = Channel.CreateUnbounded<Frame?>();
        ChannelReader<Frame?> reader = queue;
        ChannelWriter<Frame?> writer = queue;
        Check(ReferenceEquals(reader, queue.Reader) && ReferenceEquals(writer, queue.Writer));
        Check(!ReferenceEquals(reader, writer) && ReferenceEquals(reader.Completion, queue.Reader.Completion));
        var frame = new Frame(7);
        Check(writer.TryWrite(frame) && writer.TryWrite(null));
        Check(reader.TryRead(out var first) && ReferenceEquals(frame, first));
        Check(reader.TryRead(out var second) && second is null);
        Check(!reader.TryRead(out var missing) && missing is null);

        var packets = Channel.CreateBounded<Packet>(1);
        Check(packets.Reader.CanCount && packets.Reader.CanPeek && packets.Reader.Count == 0);
        Check(!packets.Reader.TryPeek(out var empty) && empty.Frame is null && empty.Sequence == 0);
        var packet = new Packet(frame, 9);
        Check(packets.Writer.TryWrite(packet));
        packet = new Packet(null, 3);
        Check(packets.Reader.Count == 1);
        Check(packets.Reader.TryPeek(out var peek) && ReferenceEquals(peek.Frame, frame) &&
            peek.Frame.Sequence == 7 && peek.Sequence == 9 && packet.Sequence == 3);
        Check(packets.Reader.TryRead(out var read) && ReferenceEquals(read.Frame, frame) && read.Sequence == 9);
        Check(packets.Reader.Count == 0);
        Console.WriteLine("values: identity, null, 9");
    }

    public static void DropModes()
    {
        CheckDropMode(BoundedChannelFullMode.DropNewest, 2, 1, 3);
        CheckDropMode(BoundedChannelFullMode.DropOldest, 1, 2, 3);
        CheckDropMode(BoundedChannelFullMode.DropWrite, 3, 1, 2);
        Console.WriteLine("drop: newest=2, oldest=1, write=3");
    }

    public static void DropCallback()
    {
        var first = new Frame(1);
        var second = new Frame(2);
        Frame? dropped = null;
        int count = 0;
        var queue = Channel.CreateBounded<Frame?>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropOldest
        }, item =>
        {
            dropped = item;
            count++;
        });
        Check(queue.Writer.TryWrite(first) && count == 0);
        Check(queue.Writer.TryWrite(second) && count == 1 && ReferenceEquals(dropped, first));
        queue.Writer.WriteAsync(null).GetAwaiter().GetResult();
        Check(count == 2 && ReferenceEquals(dropped, second));
        Check(queue.Reader.TryRead(out var value) && value is null);
        Check(queue.Writer.TryComplete() && !queue.Writer.TryWrite(first) && count == 2);
        Console.WriteLine(count);
    }

    public static void WaitAndHandoff()
    {
        var queue = Channel.CreateBounded<int>(1);
        Check(queue.Writer.WaitToWriteAsync().GetAwaiter().GetResult());
        Check(queue.Writer.TryWrite(11) && !queue.Writer.TryWrite(12));
        ValueTask<bool> writable = queue.Writer.WaitToWriteAsync();
        ValueTask pendingWrite = queue.Writer.WriteAsync(12);
        Check(!writable.IsCompleted && !pendingWrite.IsCompleted);
        Check(queue.Reader.TryRead(out int first) && first == 11);
        pendingWrite.GetAwaiter().GetResult();
        Check(!writable.IsCompleted);
        Check(queue.Reader.ReadAsync().GetAwaiter().GetResult() == 12);
        Check(writable.GetAwaiter().GetResult());

        ValueTask<bool> readable = queue.Reader.WaitToReadAsync();
        Check(!readable.IsCompleted && queue.Writer.TryWrite(13));
        Check(readable.GetAwaiter().GetResult());
        Check(queue.Reader.ReadAsync().GetAwaiter().GetResult() == 13);
        ValueTask<int> pendingRead = queue.Reader.ReadAsync();
        Check(!pendingRead.IsCompleted);
        queue.Writer.WriteAsync(14).GetAwaiter().GetResult();
        Check(pendingRead.GetAwaiter().GetResult() == 14);
        Console.WriteLine("wait: 11,12,13,14");
    }

    public static void Rendezvous()
    {
        var queue = Channel.CreateBounded<int>(0);
        Check(!queue.Writer.TryWrite(5) && !queue.Reader.TryRead(out _));
        ValueTask writer = queue.Writer.WriteAsync(6);
        Check(!writer.IsCompleted);
        Check(queue.Reader.TryRead(out int value) && value == 6);
        writer.GetAwaiter().GetResult();

        var options = new BoundedChannelOptions(1) { Capacity = 0 };
        Check(options.Capacity == 0);
        var optioned = Channel.CreateBounded<int>(options);
        ValueTask<int> reader = optioned.Reader.ReadAsync();
        Check(!reader.IsCompleted && optioned.Writer.TryWrite(7));
        Check(reader.GetAwaiter().GetResult() == 7);
        Console.WriteLine("rendezvous: 6,7");
    }

    public static void Completion()
    {
        var queue = Channel.CreateBounded<int>(1);
        Check(queue.Writer.TryWrite(17));
        Task completion = queue.Reader.Completion;
        ValueTask<bool> writable = queue.Writer.WaitToWriteAsync();
        ValueTask pendingWrite = queue.Writer.WriteAsync(18);
        queue.Writer.Complete();
        Check(!completion.IsCompleted && !queue.Writer.TryComplete() && !queue.Writer.TryWrite(19));
        Check(!writable.GetAwaiter().GetResult());
        try
        {
            pendingWrite.GetAwaiter().GetResult();
            throw new InvalidOperationException("Pending write succeeded after completion.");
        }
        catch (ChannelClosedException error)
        {
            Check(error.InnerException is null);
        }
        Check(queue.Reader.WaitToReadAsync().GetAwaiter().GetResult());
        Check(queue.Reader.ReadAsync().GetAwaiter().GetResult() == 17);
        completion.GetAwaiter().GetResult();
        Check(!queue.Reader.WaitToReadAsync().GetAwaiter().GetResult());
        try
        {
            queue.Reader.ReadAsync().GetAwaiter().GetResult();
            throw new InvalidOperationException("Read succeeded after drain.");
        }
        catch (ChannelClosedException error)
        {
            Check(error.InnerException is null);
        }
        try
        {
            queue.Writer.Complete();
            throw new InvalidOperationException("Completing twice succeeded.");
        }
        catch (ChannelClosedException)
        {
        }
        Console.WriteLine("complete: 17, drained, closed");
    }

    public static void FaultedCompletion()
    {
        var queue = Channel.CreateUnbounded<int>();
        var fault = new InvalidOperationException("broken producer");
        Task completion = queue.Reader.Completion;
        ValueTask<bool> readable = queue.Reader.WaitToReadAsync();
        ValueTask<int> read = queue.Reader.ReadAsync();
        Check(!readable.IsCompleted && !read.IsCompleted);
        Check(queue.Writer.TryComplete(fault));
        try
        {
            completion.GetAwaiter().GetResult();
            throw new InvalidOperationException("Completion lost the fault.");
        }
        catch (InvalidOperationException error)
        {
            Check(ReferenceEquals(error, fault));
        }
        try
        {
            readable.GetAwaiter().GetResult();
            throw new InvalidOperationException("Wait lost the fault.");
        }
        catch (InvalidOperationException error)
        {
            Check(ReferenceEquals(error, fault));
        }
        try
        {
            read.GetAwaiter().GetResult();
            throw new InvalidOperationException("Read lost the fault.");
        }
        catch (ChannelClosedException error)
        {
            Check(ReferenceEquals(error.InnerException, fault));
        }
        try
        {
            queue.Writer.WriteAsync(3).GetAwaiter().GetResult();
            throw new InvalidOperationException("Write lost the fault.");
        }
        catch (ChannelClosedException error)
        {
            Check(ReferenceEquals(error.InnerException, fault));
        }
        try
        {
            queue.Writer.WaitToWriteAsync().GetAwaiter().GetResult();
            throw new InvalidOperationException("Wait to write lost the fault.");
        }
        catch (InvalidOperationException error)
        {
            Check(ReferenceEquals(error, fault));
        }
        Console.WriteLine("fault: original exception retained");
    }

    public static void PendingCancellation()
    {
        var full = Channel.CreateBounded<int>(1);
        var empty = Channel.CreateUnbounded<int>();
        Check(full.Writer.TryWrite(5));
        using var cancellation = new CancellationTokenSource();
        CancellationToken token = cancellation.Token;
        ValueTask write = full.Writer.WriteAsync(6, token);
        ValueTask<bool> writable = full.Writer.WaitToWriteAsync(token);
        ValueTask<int> read = empty.Reader.ReadAsync(token);
        ValueTask<bool> readable = empty.Reader.WaitToReadAsync(token);
        Check(!write.IsCompleted && !writable.IsCompleted && !read.IsCompleted && !readable.IsCompleted);
        cancellation.Cancel();
        int canceled = 0;
        try { write.GetAwaiter().GetResult(); }
        catch (OperationCanceledException error) when (error.CancellationToken == token) { canceled++; }
        try { _ = writable.GetAwaiter().GetResult(); }
        catch (OperationCanceledException error) when (error.CancellationToken == token) { canceled++; }
        try { _ = read.GetAwaiter().GetResult(); }
        catch (OperationCanceledException error) when (error.CancellationToken == token) { canceled++; }
        try { _ = readable.GetAwaiter().GetResult(); }
        catch (OperationCanceledException error) when (error.CancellationToken == token) { canceled++; }
        Check(canceled == 4);
        Check(full.Reader.TryRead(out int value) && value == 5 && !full.Reader.TryRead(out _));
        Check(empty.Writer.TryWrite(7) && empty.Reader.TryRead(out int remaining) && remaining == 7);
        Console.WriteLine(canceled);
    }

    public static void PreCanceledOperations()
    {
        var queue = Channel.CreateBounded<int>(2);
        Check(queue.Writer.TryWrite(5));
        var token = new CancellationToken(true);
        int canceled = 0;
        try { queue.Writer.WriteAsync(6, token).GetAwaiter().GetResult(); }
        catch (OperationCanceledException error) when (error.CancellationToken == token) { canceled++; }
        try { _ = queue.Writer.WaitToWriteAsync(token).GetAwaiter().GetResult(); }
        catch (OperationCanceledException error) when (error.CancellationToken == token) { canceled++; }
        try { _ = queue.Reader.ReadAsync(token).GetAwaiter().GetResult(); }
        catch (OperationCanceledException error) when (error.CancellationToken == token) { canceled++; }
        try { _ = queue.Reader.WaitToReadAsync(token).GetAwaiter().GetResult(); }
        catch (OperationCanceledException error) when (error.CancellationToken == token) { canceled++; }
        Check(canceled == 4);
        Check(queue.Reader.TryRead(out int value) && value == 5 && !queue.Reader.TryRead(out _));
        Console.WriteLine(canceled);
    }

    private static void CheckDropMode(BoundedChannelFullMode mode, int dropped, int first, int second)
    {
        int observed = 0;
        var queue = Channel.CreateBounded<int>(new BoundedChannelOptions(2) { FullMode = mode },
            value => observed = observed * 10 + value);
        Check(queue.Writer.TryWrite(1) && queue.Writer.TryWrite(2) && queue.Writer.TryWrite(3));
        Check(observed == dropped);
        Check(queue.Reader.TryRead(out int firstRead) && firstRead == first);
        Check(queue.Reader.TryRead(out int secondRead) && secondRead == second);
        Check(!queue.Reader.TryRead(out _));
    }

    private sealed class Frame(int sequence)
    {
        public int Sequence { get; } = sequence;
    }

    private readonly struct Packet(Frame? frame, int sequence)
    {
        public Frame? Frame { get; } = frame;
        public int Sequence { get; } = sequence;
    }
}
