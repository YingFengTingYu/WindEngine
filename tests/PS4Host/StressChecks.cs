using System.Diagnostics;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Gnm;
using WindEngine.Graphics.Imaging;
using WindEngine.Platforms.PS4.Homebrew;

internal sealed class StressChecks(AppHostServices services, int seconds) : Application(services)
{
    private readonly Stopwatch clock = new();
    private readonly byte[][] retained = new byte[8][];
    private readonly int[] pixels = new int[64 * 64];
    private DeviceImage texture;
    private int frames, nextSample, samples, replacements;
    private long startHeap, endHeap;

    internal static void Run(int seconds)
    {
        if (seconds is < 1 or > 3000) throw new ArgumentOutOfRangeException(nameof(seconds));
        using (var host = new PS4Host(services => new StressChecks(services, seconds), new()
        {
            SaveDataSlot = "WindStress", MuteAudio = true, MapTouchpadToScreen = true,
            EnableKeyboard = true, EnableMouse = true, StorageDirectory = "/data/PS4Host"
        }))
        {
            var app = (StressChecks)host.Application;
            int gc = GC.CollectionCount(GC.MaxGeneration);
            host.Run();
            int collections = GC.CollectionCount(GC.MaxGeneration) - gc;
            if (app.frames < seconds || app.samples < 2 || collections < app.samples ||
                host.AudioFramesSubmitted < seconds * 12000L || app.endHeap > app.startHeap + 4 * 1024 * 1024)
                throw new Exception("Insufficient stress progress or post-GC heap growth over 4 MiB.");
            Console.WriteLine($"STRESS elapsedMs={app.clock.ElapsedMilliseconds} frames={app.frames} audio={host.AudioFramesSubmitted} " +
                $"textures={app.replacements} gc={collections} postGcDelta={app.endHeap - app.startHeap}");
        }
        Console.WriteLine("STRESS PASS exit=0");
    }

    protected override void OnInitialize() => clock.Start();

    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        if (!Input.GetGamepad(0).IsConnected) throw new Exception("Unexpected controller disconnect.");
        int slot = frames % retained.Length;
        if (retained[slot] is { } previous &&
            (previous[0] != (byte)(frames - retained.Length) || previous[^1] != (byte)slot))
            throw new Exception("Retained data changed across collections.");
        byte[] bytes = retained[slot] = new byte[65536];
        bytes[0] = (byte)frames;
        bytes[^1] = (byte)slot;
        if (frames % 60 == 0)
        {
            texture?.Dispose();
            var graphicsDriver = (GnmGraphicsDriver)Render.GraphicsDriver;
            texture = graphicsDriver.CreateImage(64, 64);
            Array.Fill(pixels, unchecked((int)0xff663300) | (replacements++ & 255));
            graphicsDriver.SetImageData(texture, pixels);
        }
        graphics.Clear(new Color(8, 16, 32));
        for (int i = 0; i < 64; ++i)
            graphics.DrawImage(texture, (i * 79 + frames) % 1216, (i * 51 + frames / 2) % 656);
        ++frames;
        int elapsed = (int)clock.Elapsed.TotalSeconds;
        if (elapsed < nextSample) return;
        Registry.SetInt("frame", frames);
        Storage.UserData.Write("test.bin", bytes);
        if (!Storage.UserData.Read("test.bin").AsSpan().SequenceEqual(bytes)) throw new Exception("Save mismatch.");
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        endHeap = GC.GetTotalMemory(false);
        if (samples++ == 0) startHeap = endHeap;
        Console.WriteLine($"STRESS seconds={elapsed} frames={frames} postGcHeap={endHeap} saves={samples}");
        if (elapsed >= seconds && samples >= 2) RequestExit();
        nextSample = Math.Min(seconds, elapsed + 10);
    }

    protected override void OnDispose() => texture?.Dispose();
}
