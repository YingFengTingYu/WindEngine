using System.Runtime.CompilerServices;
using WindEngine.Mod;

public static class EventCases
{
    private static Frame first = new();
    private static Frame second = new();
    private static TaskCompletionSource? between;
    private static Task<int>? work;
    private static int observed;

    [ModCallback("event.test")]
    public static string Execute(int operation, int value)
    {
        switch (operation)
        {
            case 0:
                first = new Frame();
                second = new Frame();
                between = new TaskCompletionSource();
                observed = 0;
                work = AcrossFrames();
                return $"{work.IsCompleted}:{first.MatchesTask(work)}";
            case 1:
                observed = 1;
                first.Fire(value);
                return $"{observed}:{work?.IsCompleted}:{first.SameCallback(second)}";
            case 2:
                second.Fire(value);
                return $"{observed}:{work?.Result}";
            case 3:
                observed = 0;
                var inline = Inline();
                return $"{observed}:{inline.IsCompleted}:{inline.Result}";
            case 4:
                return RegisterByRef();
            case 5:
                return InlineValueTask().IsCompletedSuccessfully.ToString();
            case 6:
                between?.SetResult();
                return $"{observed}:{work?.IsCompleted}:{first.SameCallback(second)}";
            case 7:
                first.Replay();
                return $"{observed}:{work?.IsCompleted}";
            case 8:
                first = new Frame { RegistrationHook = true };
                var reentrant = RegisteredWithGame();
                return $"{reentrant.IsCompleted}:{reentrant.Result}";
            case 9:
                first = new Frame();
                work = RegisteredWithGame();
                ModApi.Call("hold");
                return work.IsCompleted.ToString();
            case 10:
                return work?.Result.ToString() ?? "empty";
            case 11:
                first = new Frame { FaultResult = true };
                work = RegisteredWithGame();
                return work.IsCompleted.ToString();
            case 12:
                first.Fire(value);
                try { return work!.GetAwaiter().GetResult().ToString(); }
                catch (InvalidOperationException error) { return error.Message; }
            case 13:
                first = new Frame { FaultRegistration = true };
                observed = 0;
                try { work = RegisteredWithGame(); }
                catch (Exception) when (++observed != 0) { return "caught"; }
                return "returned";
            case 14:
                return DeepInline(value).IsCompleted.ToString();
            case 15:
                first.Replay();
                return observed.ToString();
            case 16:
                between = new TaskCompletionSource();
                work = ForwardThroughInterface();
                return work.IsCompleted.ToString();
            case 17:
                between!.SetResult();
                return work!.Result.ToString();
            default:
                throw new ArgumentOutOfRangeException(nameof(operation));
        }
    }

    [ModCallback("event.signal")]
    public static void Signal(int value) => first.Fire(value);

    private static async Task<int> AcrossFrames()
    {
        var subtotal = await first;
        observed = subtotal;
        await between!.Task;
        var more = await new ClassAwaiter(second);
        observed += more;
        return subtotal * 100 + more;
    }

    private static async Task<int> RegisteredWithGame() => await first;

    private static async Task<int> ForwardThroughInterface()
    {
        await new ForwardedAwaiter(between!.Task.GetAwaiter());
        return 42;
    }

    private static async Task DeepInline(int count)
    {
        for (int i = 0; i < count; i++)
        {
            await new InlineAwaiter<int>();
        }
    }

    private static async ValueTask<int> Inline()
    {
        await InlineTask();
        await new InlineAwaiter<string>();
        return await new InlineAwaiter<int>();
    }

    private static async Task InlineTask()
    {
        await new InlineAwaiter<Task>();
    }

    private static async ValueTask InlineValueTask()
    {
        await new InlineAwaiter<object>();
    }

    private static string RegisterByRef()
    {
        var frame = new Frame();
        var machine = new ManualMachine { Builder = AsyncTaskMethodBuilder<int>.Create(), Initial = 23 };
        var awaiter = new MutableAwaiter(frame);
        machine.Builder.AwaitUnsafeOnCompleted(ref awaiter, ref machine);
        var task = machine.Builder.Task;
        bool target = frame.MatchesTask(task);
        machine.Initial = 0;
        int mutation = awaiter.Value;
        frame.Fire(1);
        return $"{target}:{mutation}:{task.Result}";
    }

    private sealed class Frame
    {
        private Action? firstCallback;
        private Action? handlers;
        public int Value;
        public bool RegistrationHook;
        public bool FaultResult;
        public bool FaultRegistration;

        public struct Awaiter(Frame frame) : INotifyCompletion
        {
            public bool IsCompleted => false;
            void INotifyCompletion.OnCompleted(Action continuation) => frame.Register(continuation);
            public int GetResult() => frame.FaultResult ? throw new InvalidOperationException("event result failed") : frame.Value;
        }

        public Awaiter GetAwaiter() => new(this);

        public void Register(Action continuation)
        {
            firstCallback ??= continuation;
            handlers += Mark;
            handlers += continuation;
            handlers += Unexpected;
            handlers -= Unexpected;
            if (FaultRegistration)
            {
                throw new InvalidOperationException("event registration failed");
            }
            if (RegistrationHook)
            {
                ModApi.Call("signal");
            }
        }

        public void Fire(int value)
        {
            Value = value;
            var run = handlers;
            handlers = null;
            run?.Invoke();
        }

        public bool MatchesTask(Task task) => ReferenceEquals(firstCallback?.Target, task);

        public bool SameCallback(Frame other) => ReferenceEquals(firstCallback, other.firstCallback);

        public void Replay() => firstCallback?.Invoke();

        private void Mark() => observed = -Value;

        private static void Unexpected() => throw new Exception("An unsubscribed event handler ran.");
    }

    private readonly struct ForwardedAwaiter(INotifyCompletion inner) : INotifyCompletion
    {
        public ForwardedAwaiter GetAwaiter() => this;
        public bool IsCompleted => false;
        public void GetResult() { }
        void INotifyCompletion.OnCompleted(Action continuation) => inner.OnCompleted(continuation);
    }

    private sealed class ClassAwaiter(Frame frame) : ICriticalNotifyCompletion
    {
        public ClassAwaiter GetAwaiter() => this;
        public bool IsCompleted => false;
        public int GetResult() => frame.Value;
        void INotifyCompletion.OnCompleted(Action continuation) => throw new InvalidOperationException("Expected the unsafe slot.");
        void ICriticalNotifyCompletion.UnsafeOnCompleted(Action continuation) => frame.Register(continuation);
    }

    private readonly struct InlineAwaiter<T> : ICriticalNotifyCompletion
    {
        public InlineAwaiter<T> GetAwaiter() => this;
        public bool IsCompleted => false;

        void INotifyCompletion.OnCompleted(Action continuation) => throw new InvalidOperationException("Expected the unsafe slot.");

        void ICriticalNotifyCompletion.UnsafeOnCompleted(Action continuation)
        {
            observed = observed * 10 + 1;
            continuation();
            observed = observed * 10 + 3;
        }

        public int GetResult()
        {
            observed = observed * 10 + 2;
            return observed;
        }
    }

    private struct MutableAwaiter(Frame frame) : ICriticalNotifyCompletion
    {
        public int Value;
        void INotifyCompletion.OnCompleted(Action continuation) => throw new InvalidOperationException("Expected the unsafe slot.");

        void ICriticalNotifyCompletion.UnsafeOnCompleted(Action continuation)
        {
            Value = 7;
            frame.Register(continuation);
        }
    }

    private struct ManualMachine : IAsyncStateMachine
    {
        public AsyncTaskMethodBuilder<int> Builder;
        public int Initial;
        void IAsyncStateMachine.MoveNext() => Builder.SetResult(Initial);
        void IAsyncStateMachine.SetStateMachine(IAsyncStateMachine stateMachine) => Builder.SetStateMachine(stateMachine);
    }
}
