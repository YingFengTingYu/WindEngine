using System.Threading.Channels;

public static partial class ChannelReplay
{
    public static void Main(string[] args)
    {
        if (args is not [var name] ||
            typeof(ChannelReplay).GetMethod(name, Type.EmptyTypes) is not { IsStatic: true } method ||
            method.ReturnType != typeof(void))
        {
            throw new ArgumentException("Expected a channel probe name.");
        }
        method.CreateDelegate<Action>()();
    }

    public static void BoundedBurst()
    {
        Channel<int> frames = PublishBurst();
        Check(frames.Reader.TryRead(out var first) && first == 102);
        Check(frames.Reader.TryRead(out var second) && second == 103);
        Check(!frames.Reader.TryRead(out _));
        Console.WriteLine(first);
        Console.WriteLine(second);
    }

    public static void ReadPublishedFrames()
    {
        Channel<int> frames = PublishBurst();
        using var cancellation = new CancellationTokenSource();
        int observed = CollectFrames(frames.Reader, cancellation.Token).GetAwaiter().GetResult();
        Check(observed == 102 * 1000 + 103);
        Console.WriteLine(observed);
    }

    public static void CancelPendingRead()
    {
        Channel<int> frames = CreateFrames();
        using var cancellation = new CancellationTokenSource();
        Task read = ExpectCancellation(frames.Reader, cancellation.Token);
        Check(!read.IsCompleted);
        cancellation.Cancel();
        read.GetAwaiter().GetResult();
        Console.WriteLine("canceled");
    }

    private static async Task ExpectCancellation(ChannelReader<int> reader, CancellationToken token)
    {
        try
        {
            await foreach (var frame in reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Unexpected frame {frame}.");
            }
            throw new InvalidOperationException("The pending read did not observe cancellation.");
        }
        catch (OperationCanceledException error) when (error.CancellationToken == token)
        {
        }
    }

    private static Channel<int> CreateFrames() => Channel.CreateBounded<int>(new BoundedChannelOptions(2)
    {
        SingleReader = true,
        SingleWriter = false,
        FullMode = BoundedChannelFullMode.DropOldest
    });

    private static Channel<int> PublishBurst()
    {
        Channel<int> frames = CreateFrames();
        Check(frames.Writer.TryWrite(101));
        Check(frames.Writer.TryWrite(102));
        Check(frames.Writer.TryWrite(103));
        Check(frames.Writer.TryComplete());
        return frames;
    }

    private static async Task<int> CollectFrames(ChannelReader<int> frames, CancellationToken token)
    {
        int observed = 0;
        await foreach (var frame in frames.ReadAllAsync(token).ConfigureAwait(false))
        {
            observed = observed * 1000 + frame;
        }
        return observed;
    }

    private static void Check(bool condition)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Unexpected channel state.");
        }
    }
}
