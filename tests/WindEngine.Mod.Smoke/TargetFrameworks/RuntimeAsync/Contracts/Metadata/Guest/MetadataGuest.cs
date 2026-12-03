using System.Runtime.CompilerServices;
using WindEngine.Mod;

public static class MetadataGuest
{
    private static TaskCompletionSource gate = null!;
    private static Task<int> observed = null!;

    [ModCallback("runtime-async.metadata")]
    public static int Execute(int phase)
    {
        switch (phase)
        {
            case 0:
                return Run(Task.CompletedTask).GetAwaiter().GetResult();
            case 1:
                gate = new TaskCompletionSource();
                observed = Run(gate.Task);
                return observed.IsCompleted ? 1 : 0;
            case 2:
                gate.SetResult();
                return 0;
            default:
                return observed.GetAwaiter().GetResult();
        }
    }

    private static Task<int> Run(Task pending) => new ReadonlyCounter(81).After(pending);
    private static int Synchronous() => 17;
    private static Task<int> SynchronousTask(Task _) => Task.FromResult(17);

    private ref struct LocalMarker
    {
        private Span<int> values;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal LocalMarker(int length) => values = new int[length];

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal int ReadLength() => values.Length;
    }

    private readonly struct ReadonlyCounter(int number)
    {
        internal async Task<int> After(Task pending)
        {
            await pending;
            return number;
        }
    }
}
