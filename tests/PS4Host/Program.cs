using WindEngine;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Platforms.PS4.Homebrew;

try
{
    if (args.Length > 0)
    {
        switch (args[0])
        {
            case "multi": MultiplayerChecks.Run(); break;
            case "ime": ImeChecks.Run(); break;
            case "mouse": case "keyboard": HidChecks.Run(args[0] == "mouse"); break;
            case "save": case "restore": SaveChecks.Run(args[0] == "restore"); break;
            case "tone": AudioChecks.PlayStereo(); break;
            case "stress": StressChecks.Run(int.Parse(args[1])); break;
            default: throw new ArgumentException("Unknown PS4Host probe.");
        }
        return 0;
    }
    int input = PadChecks.Run();
    if (input != 0) throw new Exception($"Controller test failed with {input}");
    int audio = AudioChecks.Run();
    if (audio != 0) throw new Exception($"Audio test failed with {audio}");
    string root = $"/data/PS4HostTest-{Environment.TickCount64}";
    try
    {
        using var rejected = new PS4Host(services => new Probe(services, root),
            new() { GraphicsBackend = GraphicsBackend.Vulkan });
        throw new Exception("Unexpected graphics backend accepted");
    }
    catch (NotSupportedException) { }

    int drawn = 0;
    using (var host = new PS4Host(services => new Probe(services, root), new()
    {
        LogicalWidth = 640, LogicalHeight = 360, StorageDirectory = root,
        MuteAudio = true, BeforePresent = _ => drawn++
    }))
    {
        if (!host.IsRenderThread || !host.IsFullScreen || host.DisplayWidth != 1280 || host.DisplayHeight != 720)
            throw new Exception("Display contract mismatch");
        var app = (Probe)host.Application;
        if (!PS4System.Poll(out int pending) || pending != 0 ||
            PS4System.TryReceive((_, _) => throw new Exception("Unexpected system event.")) ||
            PS4System.SafeArea(1280, 720) != default || PS4System.Insets(1280, 720, .9f) != new WindEngine.UI.Geometry.UiThickness(64, 36))
            throw new Exception("Unexpected status, safe area or queued events.");
        Console.WriteLine("PS4HOST empty event queue, safe area and synthetic 90% insets PASS");
        host.ApplyActivity(false);
        host.ApplyActivity(false);
        if (app.IsActive || app.Changes != 1 || app.Tick(TimeSpan.Zero)) throw new Exception("Suspend failed");
        host.ApplyActivity(true);
        if (!app.IsActive || app.Changes != 2) throw new Exception("Resume failed");
        Console.WriteLine("PS4HOST simulated suspend, duplicate status and resume PASS");
        host.Run();
        if (drawn < 10 || host.AudioFramesSubmitted < 512) throw new Exception("No video or audio progress");
        Console.WriteLine($"PS4HOST frames={drawn} audio={host.AudioFramesSubmitted}");
        try
        {
            host.Run();
            throw new Exception("Host started twice");
        }
        catch (InvalidOperationException) { }
    }
    Console.WriteLine("PS4HOST PASS exit=0");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"PS4HOST FAIL {error}");
    return 1;
}

sealed class Probe(AppHostServices services, string root) : Application(services)
{
    private int frames;
    private Task<int> worker;
    internal int Changes { get; private set; }
    protected override void OnActiveChanged(bool active) => Changes++;

    protected override void OnInitialize()
    {
        if (Input.MaximumTouchCount != 0 || string.IsNullOrEmpty(GetSystemLanguage()))
            throw new Exception("Unexpected system input or language");
        var user = Storage.UserData;
        user.Write("save/slot-01.bin", "first version"u8);
        user.Write("save/slot-01.bin", "second"u8);
        File.WriteAllText(Path.Combine(root, "pending.save"), "interrupted staging file");
        var reopened = new PS4UserData(root);
        if (!reopened.Read("save/slot-01.bin").AsSpan().SequenceEqual("second"u8))
            throw new Exception("Previous save was damaged");
        Registry.SetBool("audio", false);
        Registry.SetInt("score", 1331);
        Registry.SetString("name", "赛道 01");
        Registry.SetDouble("gain", 0.375);
        Registry.SetBool("audio", true);
        var readback = new UserDataRegistry(reopened);
        if (readback.GetBool("audio") != true || readback.GetInt("score") != 1331 ||
            readback.GetString("name") != "赛道 01" || readback.GetDouble("gain") != 0.375 ||
            File.Exists(Path.Combine(root, "pending.save")))
            throw new Exception("Settings round trip failed");
        Console.WriteLine($"PS4HOST saves and UTF-8 settings PASS language={GetSystemLanguage()}");
        worker = Task.Run(() =>
        {
            Directory.CreateDirectory(Storage.CacheDirectory);
            string file = Path.Combine(Storage.CacheDirectory, "worker.txt");
            File.WriteAllText(file, "OpenOrbis");
            GC.Collect();
            return File.ReadAllText(file).Length;
        });
    }

    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(new Color(25, 38, 60));
        if (++frames < 12 || !worker.IsCompleted) return;
        if (worker.GetAwaiter().GetResult() != 9) throw new Exception("Background I/O failed");
        Console.WriteLine("PS4HOST background cache and GC PASS");
        RequestExit();
    }
}
