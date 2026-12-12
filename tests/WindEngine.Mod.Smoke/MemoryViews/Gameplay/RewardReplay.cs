using Hello.Mod.Game;
using WindEngine;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("rewards.cast", "System.Int32", ["System.Int32", "System.Int32"])]
[assembly: ModHookExport("rewards.memory", "System.Int32", ["System.Int32", "System.Int32"])]

internal static class RewardReplay
{
    internal static void Run(string test, string mods)
    {
        if (!BitConverter.IsLittleEndian)
        {
            throw new PlatformNotSupportedException("The replay uses a little-endian reward table.");
        }

        const int shrineQuest = 0x0271;
        const int caravanQuest = 0x039A;
        const string guest = "RewardGuest.dll";
        var host = new HeadlessHost();
        var driver = TestGraphics.Create(host);
        using var game = new RewardGame(new AppHostServices(driver, host, host, _ => { }, null), test);
        game.Initialize();
        var backend = new DotNetModBackend().WithPackageFileSystem();
        using var slot = new ModSession(typeof(RewardGame).Assembly);
        var original = LoadPackage("net10.0");
        var replacement = LoadPackage("net11.0");
        var damaged = new ModPackage(guest, new Dictionary<string, byte[]> { [guest] = [0] });

        Tick("install net10.0 and queue shrine reward", RewardAction.Queue, shrineQuest, 0, () => slot.Reload(backend, original));
        Tick("boost shrine reward", RewardAction.Boost, 3, 0);
        Tick("collect boosted shrine reward", RewardAction.Collect, 0, 8);
        Tick("queue caravan reward in net10.0", RewardAction.Queue, caravanQuest, 8);
        Tick("reject damaged replacement and boost pending reward", RewardAction.Boost, 1, 8, RejectDamagedReplacement);
        Tick("collect reward from the original session", RewardAction.Collect, 0, 20);
        Tick("queue another caravan reward in net10.0", RewardAction.Queue, caravanQuest, 20);
        Tick("reload net11.0 with a reward pending", RewardAction.Collect, 0, 20, () => slot.Reload(backend, replacement));
        Tick("queue caravan reward in net11.0", RewardAction.Queue, caravanQuest, 20);
        Tick("boost caravan reward", RewardAction.Boost, 4, 20);
        Tick("collect boosted net11.0 reward", RewardAction.Collect, 0, 41);
        Tick("queue shrine reward in net11.0", RewardAction.Queue, shrineQuest, 41);
        Tick("reload net10.0 with a reward pending", RewardAction.Collect, 0, 41, () => slot.Reload(backend, original));
        Tick("queue caravan reward in reinstalled net10.0", RewardAction.Queue, caravanQuest, 41);
        Tick("boost the reinstalled reward", RewardAction.Boost, 2, 41);
        Tick("collect boosted net10.0 reward", RewardAction.Collect, 0, 54);
        Tick("queue shrine reward before unload", RewardAction.Queue, shrineQuest, 54);
        Tick("unload with a reward pending", RewardAction.Collect, 0, 54, slot.Dispose, hooked: false);
        Tick("tick again after unload", RewardAction.Queue, caravanQuest, 54, hooked: false);
        Console.WriteLine($"PASS {test}: {game.FramesObserved} game frames, net10.0 -> net11.0 -> net10.0 -> unload.");

        ModPackage LoadPackage(string framework)
        {
            const string table = "rewards.bin";
            string directory = Path.Combine(mods, framework);
            string callbacks = Path.Combine(directory, test);
            var files = new Dictionary<string, byte[]>
            {
                [table] = File.ReadAllBytes(Path.Combine(directory, table))
            };
            foreach (string path in Directory.EnumerateFiles(callbacks, "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(callbacks, path).Replace('\\', '/');
                files.Add(relative, File.ReadAllBytes(path));
            }
            return new ModPackage(guest, files);
        }

        void RejectDamagedReplacement()
        {
            try
            {
                slot.Reload(backend, damaged);
            }
            catch (BadImageFormatException)
            {
                return;
            }
            throw new InvalidOperationException("The damaged replacement was accepted.");
        }

        void Tick(string stage, RewardAction action, int value, int expectedScore, Action? change = null, bool hooked = true)
        {
            if (change != null)
            {
                game.Loop.Post(change);
            }
            game.Action = action;
            game.Value = value;
            int frame = game.FramesObserved + 1;
            try
            {
                game.Tick(game.Frames.Step);
            }
            catch (Exception error)
            {
                throw new InvalidOperationException($"Frame {frame} ({stage}) failed.", error);
            }
            if (game.FramesObserved != frame || game.Score != expectedScore || game.Hooked != hooked)
            {
                throw new InvalidOperationException($"Frame {frame} ({stage}) returned score {game.Score} and hook {game.Hooked}.");
            }
            var framePixels = driver.ReadFrame();
            for (int x = 0; x < driver.BackBufferWidth; x++)
            {
                var pixel = x < expectedScore ? Color.White : Color.Black;
                if ((uint)framePixels[x] != pixel.ToInt())
                {
                    throw new InvalidOperationException($"Frame {frame} ({stage}) rendered an incorrect score bar at {x}.");
                }
            }
            Console.WriteLine($"Frame {frame}: {stage}, score={game.Score}, hook={game.Hooked}");
        }
    }
}

internal sealed class RewardGame(AppHostServices services, string test) : Application(services)
{
    private readonly string hook = typeof(RewardGame).Assembly.GetName().Name + ":rewards." + test;

    public RewardAction Action { get; set; }
    public int Value { get; set; }
    public int FramesObserved { get; private set; }
    public int Score { get; private set; }
    public bool Hooked { get; private set; }

    protected override void OnUpdate(TimeSpan elapsed)
    {
        FramesObserved++;
        Hooked = ModDispatch.TryInvoke(hook, this, [(int)Action, Value], (_, _) => 0, out var reward);
        if (Hooked)
        {
            Score += ModDispatch.ReadResult<int>(reward, hook);
        }
    }

    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(Color.Black);
        graphics.SetColor(Color.White);
        graphics.FillRect(0, 0, Score, 1);
    }
}
