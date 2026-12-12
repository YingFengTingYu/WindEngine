using Hello.Mod.Game;
using WindEngine;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("frame.award", "System.Void", ["System.Int32", "System.Int32"])]
[assembly: ModHookExport("frame.quest", "System.Void", ["System.Int32", "System.Int32", "System.Int32"])]

internal static class FrameScenario
{
    internal static void Run(byte[] assembly, byte[] symbols, Action<string> report,
        Action<string, int[], int, int>? present = null)
    {
        const string dll = "FrameGuest.dll";
        const string pdb = "FrameGuest.pdb";
        var package = new ModPackage(dll, new Dictionary<string, byte[]>
        {
            [dll] = assembly,
            [pdb] = symbols
        });
        var invalid = new ModPackage(dll, new Dictionary<string, byte[]> { [dll] = [0] });
        var host = new HeadlessHost();
        var driver = TestGraphics.Create(host);
        using var game = new FrameGame(new AppHostServices(driver, host, host, _ => { }, null));
        game.Initialize();
        var backend = new DotNetModBackend();
        using var active = new ModSession(typeof(FrameGame).Assembly) { GameApi = game.ApplyModEvent };
        using var replacement = new ModSession(typeof(FrameGame).Assembly) { GameApi = game.ApplyModEvent };

        Tick("install and suspend the default source", Operation.BeginInline, 0, 0, () => active.Reload(backend, package));
        Tick("finish the default source", Operation.Finish, 11, 11);
        Tick("suspend the asynchronously completing source", Operation.BeginQueued, 0, 11);
        Tick("reject a replacement and finish the previous source", Operation.Finish, 13, 24, () =>
        {
            try { active.Reload(backend, invalid); }
            catch (BadImageFormatException) { return; }
            throw new InvalidOperationException("The damaged replacement DLL was accepted.");
        });
        Tick("suspend before successful replacement", Operation.BeginInline, 0, 24);
        Tick("successfully replace the suspended source", Operation.Finish, 90, 24, () => active.Reload(backend, package));
        Tick("suspend in the replacement", Operation.BeginInline, 0, 24);
        Tick("finish the replacement", Operation.Finish, 17, 41);
        Tick("suspend before unloading", Operation.BeginQueued, 0, 41);
        Tick("unload with a suspended award", Operation.Finish, 90, 41, active.Dispose);
        Tick("install an independent session", Operation.Finish, 90, 41, () => replacement.Reload(backend, package));
        Tick("suspend in the independent session", Operation.BeginQueued, 0, 41);
        Tick("finish the independent session", Operation.Finish, 19, 60);

        report("PASS cross-frame mod awaits, debug source locations, reload rollback and session isolation.");

        QuestTick("start a quest for the first entity", QuestEvent.Begin, 101, 0, 60);
        QuestTick("remove the entity and cancel its pending reward", QuestEvent.Remove, 101, 0, 60);
        QuestTick("start a quest for the next entity", QuestEvent.Begin, 202, 0, 60);
        QuestTick("receive a late completion for the removed entity", QuestEvent.Complete, 101, 90, 60);
        QuestTick("reward the next entity", QuestEvent.Complete, 202, 1, 61);
        QuestTick("start a quest before reloading the mod", QuestEvent.Begin, 303, 0, 61);
        QuestTick("reload and receive completion for the old quest", QuestEvent.Complete, 303, 90, 61,
            () => replacement.Reload(backend, package));
        QuestTick("start a quest in the reloaded mod", QuestEvent.Begin, 404, 0, 61);
        QuestTick("reward the entity in the reloaded mod", QuestEvent.Complete, 404, 2, 63);

        report("PASS quest cancellation on entity removal, late completion, and mod reload across 9 game frames.");

        void Tick(string stage, Operation operation, int points, int expectedScore, Action? change = null)
        {
            game.NextOperation = operation;
            game.NextPoints = points;
            CheckFrame(stage, expectedScore, change);
            Present(stage);
        }

        void QuestTick(string stage, QuestEvent operation, int entity, int points, int expectedScore, Action? change = null)
        {
            game.NextQuest = (operation, entity);
            game.NextPoints = points;
            CheckFrame(stage, expectedScore, change);

            bool removed = operation == QuestEvent.Remove;
            (int Frame, int Entity)? expectedCancellation = removed ? (game.Updates, entity) : null;
            if (game.QuestCanceled != expectedCancellation)
            {
                throw new InvalidOperationException($"{stage}: unexpected quest cancellation {game.QuestCanceled}.");
            }
            var expectedPixel = removed ? Color.Black : Color.White;
            if ((uint)driver.ReadFrame()[driver.BackBufferWidth] != expectedPixel.ToInt())
            {
                throw new InvalidOperationException($"{stage}: the quest entity marker did not match the scene.");
            }
            Present(stage);
        }

        void CheckFrame(string stage, int expectedScore, Action? change)
        {
            if (change != null)
            {
                game.Loop.Post(change);
            }
            int before = game.Updates;
            game.Tick(game.Frames.Step);
            if (game.Updates != before + 1 || game.Score != expectedScore)
            {
                throw new InvalidOperationException($"{stage}: expected one update and score {expectedScore}, got {game.Updates - before} and {game.Score}.");
            }
            var framePixels = driver.ReadFrame();
            for (int x = 0; x < driver.BackBufferWidth; x++)
            {
                var expectedPixel = x < expectedScore ? Color.White : Color.Black;
                if ((uint)framePixels[x] != expectedPixel.ToInt())
                {
                    throw new InvalidOperationException($"{stage}: score bar did not match the new score.");
                }
            }
        }

        void Present(string stage) =>
            present?.Invoke(stage, driver.ReadFrame().ToArray(), driver.BackBufferWidth, driver.BackBufferHeight);
    }
}

internal enum Operation
{
    BeginInline,
    BeginQueued,
    Finish
}

internal enum QuestEvent
{
    Begin,
    Remove,
    Complete
}

internal sealed class FrameGame(AppHostServices services) : Application(services)
{
    private static readonly string HookPrefix = typeof(FrameGame).Assembly.GetName().Name + ":frame.";
    private int? questEntity;

    public Operation NextOperation { get; set; }
    public (QuestEvent Event, int Entity)? NextQuest { get; set; }
    public int NextPoints { get; set; }
    public int Score { get; private set; }
    public int Updates { get; private set; }
    public (int Frame, int Entity)? QuestCanceled { get; private set; }

    protected override void OnUpdate(TimeSpan elapsed)
    {
        Updates++;
        QuestCanceled = null;
        if (NextQuest is { } quest)
        {
            if (quest.Event == QuestEvent.Begin)
            {
                questEntity = quest.Entity;
            }
            else if (quest.Event == QuestEvent.Remove && questEntity == quest.Entity)
            {
                questEntity = null;
            }
            ModDispatch.TryInvoke(HookPrefix + "quest", this, [(int)quest.Event, quest.Entity, NextPoints], (_, _) => null, out _);
            NextQuest = null;
            return;
        }
        ModDispatch.TryInvoke(HookPrefix + "award", this, [(int)NextOperation, NextPoints], (_, _) => null, out _);
    }

    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(Color.Black);
        graphics.SetColor(Color.White);
        graphics.FillRect(0, 0, Score, 1);
        if (questEntity.HasValue)
        {
            graphics.FillRect(0, 1, 1, 1);
        }
    }

    internal object? ApplyModEvent(object? receiver, string name, object?[] args)
    {
        if (receiver != this || Current != this || !Loop.CheckAccess() ||
            args is not [.., string file, int line] || line <= 0 || !file.EndsWith("FrameAwards.cs", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The mod callback did not run on the active game's frame with guest source symbols.");
        }
        if (name == "credit" && args is [int points, _, _] && NextQuest == null)
        {
            Score += points;
        }
        else if (name == "creditQuest" && args is [int rewardedEntity, int reward, _, _] &&
            NextQuest == (QuestEvent.Complete, rewardedEntity) && questEntity == rewardedEntity)
        {
            Score += reward;
        }
        else if (name == "cancelQuest" && args is [int removedEntity, _, _] &&
            NextQuest == (QuestEvent.Remove, removedEntity) && questEntity == null && QuestCanceled == null)
        {
            QuestCanceled = (Updates, removedEntity);
        }
        else
        {
            throw new InvalidOperationException($"The mod called {name} outside the matching gameplay event.");
        }
        return null;
    }
}
