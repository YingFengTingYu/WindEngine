using System.Threading.Channels;

public static partial class ChannelReplay
{
    public static void ResumedIteration()
    {
        var channel = Channel.CreateUnbounded<int>(new UnboundedChannelOptions
        {
            SingleReader = true,
            AllowSynchronousContinuations = true
        });
        Task<int> reading = CollectUntilCompleted(channel.Reader);
        Check(!reading.IsCompleted);
        Check(channel.Writer.TryWrite(21) && channel.Writer.TryWrite(32));
        Check(!reading.IsCompleted && channel.Writer.TryComplete());
        int result = reading.GetAwaiter().GetResult();
        Check(result == 2132);
        Console.WriteLine(result);
    }

    public static void EarlyIterationExit()
    {
        var channel = Channel.CreateBounded<int>(2);
        Check(channel.Writer.TryWrite(8) && channel.Writer.TryWrite(9));
        int first = TakeFirst(channel.Reader).GetAwaiter().GetResult();
        Check(first == 8 && channel.Reader.TryRead(out int last) && last == 9);
        Check(channel.Writer.TryWrite(10));
        var expected = new InvalidOperationException("consumer fault");
        try
        {
            ThrowInIteration(channel.Reader, expected).GetAwaiter().GetResult();
            throw new InvalidOperationException("Iteration body lost the exception.");
        }
        catch (InvalidOperationException error)
        {
            Check(ReferenceEquals(error, expected));
        }
        Check(channel.Writer.TryWrite(11) && channel.Writer.TryComplete());
        Check(CollectFrames(channel.Reader, default).GetAwaiter().GetResult() == 11);
        Console.WriteLine("iteration cleanup: 8,9,10,11");
    }

    public static void FaultedIteration()
    {
        var channel = Channel.CreateBounded<Frame>(1);
        var frame = new Frame(41);
        Check(channel.Writer.TryWrite(frame));
        var fault = new InvalidOperationException("producer fault");
        int result = ObserveIterationFault(channel.Reader, frame, fault).GetAwaiter().GetResult();
        Check(result == 41);
        Console.WriteLine(result);

        async Task<int> ObserveIterationFault(ChannelReader<Frame> reader, Frame expected, InvalidOperationException expectedFault)
        {
            Check(channel.Writer.TryComplete(expectedFault));
            int sequence = 0;
            try
            {
                await foreach (var item in reader.ReadAllAsync().ConfigureAwait(false))
                {
                    Check(ReferenceEquals(item, expected));
                    sequence = item.Sequence;
                }
                throw new InvalidOperationException("Iteration lost the producer fault.");
            }
            catch (InvalidOperationException error)
            {
                Check(ReferenceEquals(error, expectedFault));
            }
            return sequence;
        }
    }

    private static async Task<int> CollectUntilCompleted(ChannelReader<int> reader)
    {
        int result = 0;
        await foreach (int item in reader.ReadAllAsync())
        {
            result = result * 100 + item;
        }
        return result;
    }

    private static async Task<int> TakeFirst(ChannelReader<int> reader)
    {
        await foreach (int item in reader.ReadAllAsync().ConfigureAwait(false))
        {
            return item;
        }
        throw new InvalidOperationException("Channel did not contain an item.");
    }

    private static async Task ThrowInIteration(ChannelReader<int> reader, InvalidOperationException fault)
    {
        await foreach (int item in reader.ReadAllAsync().ConfigureAwait(false))
        {
            Check(item == 10);
            throw fault;
        }
        throw new InvalidOperationException("Channel did not contain an item.");
    }
}
