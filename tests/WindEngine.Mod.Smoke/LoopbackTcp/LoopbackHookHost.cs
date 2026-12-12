using Hello.Mod.Game;
using WindEngine;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Mod;

[assembly: ModHookExport("loopback.tick", "System.Int32", ["System.Int32", "System.Int32", "System.Int32"])]

internal sealed class LoopbackHookHost : IDisposable
{
    private readonly int thread = Environment.CurrentManagedThreadId;
    private readonly LoopbackGame? game;

    internal LoopbackHookHost(bool useGame)
    {
        if (useGame)
        {
            var host = new HeadlessHost();
            var driver = new HeadlessGraphicsDriver(host);
            game = new LoopbackGame(new AppHostServices(driver, host, host, _ => { }, null));
            game.Initialize();
        }
    }

    internal ModSession CreateSession(Func<object?, string, object?[], object?>? api = null) =>
        new(typeof(LoopbackHookHost).Assembly) { GameApi = api };

    internal object? Invoke(string hook, object?[] arguments)
    {
        return game == null ? Dispatch() : game.OnFrame(Dispatch);

        object? Dispatch() => ModDispatch.TryInvoke($"LoopbackTcp:{hook}", game, arguments, (_, _) => -1, out var result)
            ? result
            : throw new InvalidOperationException($"Missing hook {hook}.");
    }

    internal void VerifyCallbackContext(object? receiver)
    {
        if (Environment.CurrentManagedThreadId != thread || receiver != game ||
            game != null && (Application.Current != game || !game.Loop.CheckAccess() || !game.RunningHook))
        {
            throw new InvalidOperationException("The guest resumed outside the active host callback.");
        }
    }

    public void Dispose() => game?.Dispose();

    private sealed class LoopbackGame(AppHostServices services) : Application(services)
    {
        internal bool RunningHook { get; private set; }
        private Func<object?>? hook;
        private object? result;
        private int updates;

        internal object? OnFrame(Func<object?> run)
        {
            int before = updates;
            hook = run;
            try
            {
                Tick(Frames.Step);
                if (updates != before + 1)
                {
                    throw new InvalidOperationException("Expected one WindEngine update to dispatch the hook.");
                }
                return result;
            }
            catch
            {
                Frames.Reset();
                throw;
            }
            finally
            {
                hook = null;
            }
        }

        protected override void OnUpdate(TimeSpan elapsed)
        {
            updates++;
            RunningHook = true;
            try { result = hook!(); }
            finally { RunningHook = false; }
        }

        protected override void OnDraw(DrawingContext graphics, double interpolation) => graphics.Clear(Color.Black);
    }
}
