#nullable enable
using Bootsharp;
using VertexGame;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;
using WindEngine.Mod.JavaScript;
using WindEngine.Mod.Lua;

public static partial class WebModProbe
{
    private static BrowserResultReplay? pendingResultReplay;

    [Export]
    public static string RunHookReferences(byte[] guest)
    {
        RequireNativeBrowser();
        var rules = new BrowserReferenceRules();
        var assembly = typeof(BrowserReferenceRules).Assembly;
        using var lua = new ModSession(assembly);
        using var dll = new ModSession(assembly);
        using var js = new ModSession(assembly);
        lua.Reload(new LuaModBackend(), ModPackage.FromText("references.lua", """
            hook('score', function(points, label)
              assert(label.value == 'dll')
              points.value = points.value + 100
              label.value = 'lua'
              local result = proceed()
              assert(label.value == 'host')
              points.value = points.value + 200
              label.value = label.value .. '-lua'
              return result + 200
            end)
            hook('alias', function(first, second)
              assert(first == second)
              second.value = second.value + 100
              return proceed()
            end)
            """));
        dll.Reload(new DotNetModBackend(), HookGuestPackage("HookReferenceGuest.dll", guest));
        var jsBackend = new JavaScriptModBackend();
        js.Reload(jsBackend, ModPackage.FromText("references.js", """
            hook('score', (points, label, mode) => {
              if (label.value !== null) throw new Error('Unexpected out input');
              points.value += 1;
              label.value = 'js';
              if (mode === 5) throw new Error('browser ref exception');
              const result = proceed();
              points.value += 2;
              label.value += '-js';
              return result + 2;
            });
            hook('alias', (first, second) => {
              if (first !== second || first.value !== 5) throw new Error('Reference alias lost');
              first.value += 1;
              return proceed();
            });
            """));

        int points = 10;
        int score = rules.Score(ref points, out var label, 0);
        CheckHookCapability(score == 1343 && points == 1343 && label == "host-lua-dll-js", "three-layer ref/out");
        int alias = 5;
        CheckHookCapability(BrowserReferenceRules.Alias(out alias, ref alias) == 2232 && alias == 1116, "aliased ref/out");
        long wide = 1L << 55;
        BrowserReferenceRules.Wide(ref wide);
        CheckHookCapability(wide == (1L << 55) + 1, "exact DLL-only ref");
        int failedPoints = 10;
        string? failedLabel = null;
        ExpectHookError(() => rules.Score(ref failedPoints, out failedLabel, 5), "browser ref exception");
        CheckHookCapability(failedPoints == 11 && failedLabel == "js", "exception writeback");

        js.Reload(jsBackend, ModPackage.FromText("references-v2.js", """
            hook('score', (points, label) => { points.value *= 3; label.value = 'reloaded'; return points.value; });
            """));
        int replacementPoints = 10;
        int replacementScore = rules.Score(ref replacementPoints, out var replacementLabel, 0);
        CheckHookCapability(replacementScore == 30 && replacementPoints == 30 && replacementLabel == "reloaded", "ref/out reload");
        return $"{score},{points},{label}|{alias}|{wide}|{failedPoints},{failedLabel}|{replacementScore},{replacementPoints},{replacementLabel}";
    }

    [Export]
    public static string RunHookStructures(byte[] guest, byte[] replacement, byte[] mismatch)
    {
        RequireNativeBrowser();
        var board = new Board();
        var assembly = typeof(Board).Assembly;
        var vertex = new Vertex(2.5f, 4.25, true, 7, 12);
        using var lua = new ModSession(assembly);
        using var js = new ModSession(assembly);
        using var dll = new ModSession(assembly);
        lua.Reload(new LuaModBackend(), ModPackage.FromText("vertex.lua", """
            hook('board.move', function(v, speed)
              assert(v.X == 2.5 and v.Tile == 7 and speed == 2)
              v.X = 999
              local r = proceed()
              return { X = r.X + 3, Y = r.Y + v.Y, Lit = r.Lit, Tile = r.Tile + 2, Serial = r.Serial + 10 }
            end)
            """));
        js.Reload(new JavaScriptModBackend(), ModPackage.FromText("vertex.js", """
            hook('board.move', (v, speed) => {
              if (v.X !== 2.5 || v.Y !== 4.25 || speed !== 2) throw new Error('Wrong vertex copy');
              const r = proceed();
              return { X: r.X * 2, Y: r.Y + 2, Lit: !r.Lit, Tile: r.Tile + v.Tile, Serial: r.Serial + 100 };
            });
            """));
        var backend = new DotNetModBackend();
        dll.Reload(backend, HookGuestPackage("Guest.dll", guest));
        long first = Observe(1123);
        dll.Reload(backend, HookGuestPackage("Guest.dll", replacement));
        long next = Observe(2123);
        ExpectHookError(() => dll.Reload(backend, HookGuestPackage("Guest.dll", mismatch)), "requires the published field layout");
        long afterRejection = Observe(2123);
        CheckHookCapability(board.Moves == 3 && vertex.X == 2.5f && vertex.Y == 4.25, "original board and readonly vertex");
        return $"{first},{next},{afterRejection}|{board.Moves}";

        long Observe(long serial)
        {
            var result = board.Move(vertex, 2);
            CheckHookCapability(result.X == 17.5f && result.Y == 14 && result.Lit && result.Tile == 18 && result.Serial == serial,
                "three-layer readonly vertex result");
            return result.Serial;
        }
    }

    [Export]
    public static void BeginHookResultReplay(byte[] guest)
    {
        RequireNativeBrowser();
        pendingResultReplay?.Dispose();
        pendingResultReplay = new BrowserResultReplay(guest);
    }

    [Export]
    public static string CompleteHookResultReplay()
    {
        RequireNativeBrowser();
        using var replay = pendingResultReplay ?? throw new InvalidOperationException("No pending result replay.");
        pendingResultReplay = null;
        return replay.Finish();
    }

    private static ModPackage HookGuestPackage(string name, byte[] bytes) => new(name, new Dictionary<string, byte[]> { [name] = bytes });

    private static void CheckHookCapability(bool passed, string description)
    {
        if (!passed) throw new InvalidOperationException($"Browser Hook capability failed ({description}).");
    }

    private static void ExpectHookError(Action action, string expected)
    {
        try { action(); }
        catch (Exception error) when (error.ToString().Contains(expected, StringComparison.Ordinal)) { return; }
        throw new InvalidOperationException($"Expected browser Hook error '{expected}'.");
    }

    private sealed class BrowserReferenceRules
    {
        [ModHook("score")]
        internal int Score(ref int points, out string? label, int mode)
        {
            points += 1000;
            label = "host";
            return points;
        }

        [ModHook("alias")]
        internal static int Alias(out int first, ref int second)
        {
            first = second + 1000;
            return first + second;
        }

        [ModHook("wide")]
        internal static void Wide(ref long points) => points += 2;
    }

    private sealed class BrowserResultReplay : IDisposable
    {
        private readonly BrowserCompletionRules rules = new();
        private readonly ModSession lua;
        private readonly ModSession dll;
        private readonly ModSession js;
        private readonly JavaScriptModBackend jsBackend = new();
        private readonly BrowserGameContext gameContext = new();
        private readonly Task<int> pendingTask;
        private readonly ValueTask<int> pendingValueTask;
        private int observations;

        internal BrowserResultReplay(byte[] guest)
        {
            var assembly = typeof(BrowserCompletionRules).Assembly;
            lua = new ModSession(assembly);
            dll = new ModSession(assembly);
            js = new ModSession(assembly)
            {
                GameApi = (target, name, _) => name == "observe" && ReferenceEquals(target, rules) &&
                    SynchronizationContext.Current == gameContext ? ++observations : throw new InvalidOperationException("Result ran outside the game loop.")
            };
            try
            {
                lua.Reload(new LuaModBackend(), ModPackage.FromText("completion.lua", """
                    hook('async.award', function(points) return proceed() + points end)
                    hook('async.value', function(points) return proceed() + points end)
                    """));
                dll.Reload(new DotNetModBackend(), HookGuestPackage("HookReferenceGuest.dll", guest));
                Install(3);

                var previous = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(gameContext);
                try
                {
                    pendingTask = rules.Award(10);
                    pendingValueTask = rules.Value(5);
                }
                finally { SynchronizationContext.SetSynchronizationContext(previous); }
                CheckHookCapability(!pendingTask.IsCompleted && !pendingValueTask.IsCompleted && observations == 0,
                    "both results suspend before running hooks");
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal string Finish()
        {
            CheckHookCapability(!pendingTask.IsCompleted && !pendingValueTask.IsCompleted && observations == 0,
                "results remain suspended across browser turns");
            Install(4);
            rules.Completion.SetResult(5);
            gameContext.Drain();
            CheckHookCapability(pendingTask.IsCompletedSuccessfully && pendingValueTask.IsCompletedSuccessfully,
                "completion resumed without a worker or waiting");
            int award = pendingTask.GetAwaiter().GetResult();
            int value = pendingValueTask.GetAwaiter().GetResult();
            CheckHookCapability(award == 108 && value == 60 && observations == 2, "hot-swapped Task and ValueTask result hooks");
            return $"{award},{value},{observations}";
        }

        private void Install(int multiplier) => js.Reload(jsBackend, ModPackage.FromText("completion.js", $$"""
            hook('async.award', () => { game('observe'); return proceed() * {{multiplier}}; });
            hook('async.value', () => { game('observe'); return proceed() * {{multiplier}}; });
            """));

        public void Dispose()
        {
            js.Dispose();
            dll.Dispose();
            lua.Dispose();
        }
    }

    private sealed class BrowserCompletionRules
    {
        internal readonly TaskCompletionSource<int> Completion = new();

        [ModResultHook("async.award")]
        internal async Task<int> Award(int points) => points + await Completion.Task;

        [ModResultHook("async.value")]
        internal async ValueTask<int> Value(int points) => points + await Completion.Task;
    }

    private sealed class BrowserGameContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> continuation = new();

        public override void Post(SendOrPostCallback callback, object? state) => continuation.Enqueue((callback, state));

        internal void Drain()
        {
            var previous = Current;
            SetSynchronizationContext(this);
            try
            {
                while (continuation.TryDequeue(out var item)) item.Callback(item.State);
            }
            finally { SetSynchronizationContext(previous); }
        }
    }
}
