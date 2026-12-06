using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

public static class RuntimeCapabilityCases
{
    public static void InterpreterCapabilities()
    {
        if (RuntimeFeature.IsDynamicCodeCompiled || RuntimeFeature.IsDynamicCodeSupported || Sse2.IsSupported || Sse2.X64.IsSupported ||
            Vector.IsHardwareAccelerated || Vector64.IsHardwareAccelerated || Vector128.IsHardwareAccelerated ||
            Vector256.IsHardwareAccelerated || Vector512.IsHardwareAccelerated)
        {
            throw new InvalidOperationException("The interpreter advertised an unavailable execution capability.");
        }
    }

    public static void SkipInitPreservesValue()
    {
        int number = 42;
        object marker = new();
        object alias = marker;
        Unsafe.SkipInit(out number);
        Unsafe.SkipInit(out alias);
        if (number != 42 || !ReferenceEquals(alias, marker))
        {
            throw new InvalidOperationException("SkipInit changed its destination.");
        }
    }

    public static void WorkerRemainsUnstarted()
    {
        int called = 0;
        var plain = new Thread(() => called++);
        var parameterized = new Thread(_ => called++);
        if (plain.IsAlive || parameterized.IsAlive || !Thread.CurrentThread.IsAlive ||
            plain.ManagedThreadId == parameterized.ManagedThreadId || plain.ManagedThreadId == Thread.CurrentThread.ManagedThreadId)
        {
            throw new InvalidOperationException("Invalid guest worker identity or state.");
        }

        try { plain.Start(); throw new InvalidOperationException("Worker started."); }
        catch (PlatformNotSupportedException) { }
        try { parameterized.Start(42); throw new InvalidOperationException("Parameterized worker started."); }
        catch (PlatformNotSupportedException) { }
        try { _ = new Thread((ThreadStart)null!); throw new InvalidOperationException("Null entry accepted."); }
        catch (ArgumentNullException) { }
        if (called != 0 || plain.IsAlive || parameterized.IsAlive)
        {
            throw new InvalidOperationException("Worker executed.");
        }
    }

    public static void StackCheckPrecedesDepthLimit()
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack() || !FindLimit())
        {
            throw new InvalidOperationException("Stack probe failed.");
        }
    }

    public static void ThreadPoolRemainsUnavailable()
    {
        int calls = 0;
        try { ThreadPool.QueueUserWorkItem(_ => calls++, null); throw new InvalidOperationException("A task was queued."); }
        catch (PlatformNotSupportedException) { }
        if (calls != 0)
        {
            throw new InvalidOperationException("Thread pool work ran inline.");
        }
    }

    public static void LocalEventState()
    {
        using var manual = new ManualResetEvent(false);
        using var once = new AutoResetEvent(true);
        WaitHandle[] both = [manual, once];
        if (WaitHandle.WaitAll(both, 0) || WaitHandle.WaitAny(both, 0) != 1 ||
            WaitHandle.WaitAny(both, 0) != WaitHandle.WaitTimeout)
        {
            throw new Exception("Incorrect atomic event consumption.");
        }

        manual.Set();
        once.Set();
        if (!WaitHandle.WaitAll(both, 0) || !manual.WaitOne() || once.WaitOne(0))
        {
            throw new Exception("Incorrect reset behavior.");
        }

        manual.Reset();
        try { manual.WaitOne(); throw new Exception("An unbounded wait returned."); }
        catch (PlatformNotSupportedException) { }
        using var slim = new ManualResetEventSlim(false);
        if (slim.Wait(0) || slim.IsSet)
        {
            throw new Exception("Unsignaled slim event.");
        }

        slim.Set();
        slim.Wait();
        slim.Reset();
        if (slim.Wait(TimeSpan.Zero))
        {
            throw new Exception("Slim event failed to reset.");
        }

        manual.Dispose();
        try { manual.WaitOne(0); throw new Exception("Disposed event allowed a wait."); }
        catch (ObjectDisposedException) { }
    }

    public static void RedirectedControlC()
    {
        try { _ = Console.TreatControlCAsInput; throw new Exception("Virtual input reported a terminal."); }
        catch (IOException) { }
        try { Console.TreatControlCAsInput = true; throw new Exception("Virtual input accepted a terminal mode."); }
        catch (IOException) { }
    }

    private static bool FindLimit()
    {
        if (RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            return FindLimit();
        }

        try { RuntimeHelpers.EnsureSufficientExecutionStack(); }
        catch (InsufficientExecutionStackException) { return true; }
        return false;
    }
}
