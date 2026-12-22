using WindEngine;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Platforms.PS4.Homebrew;

internal sealed class SaveChecks(AppHostServices services, bool restore) : Application(services)
{
    internal static void Run(bool restore)
    {
        foreach (string invalid in new[] { "", "../outside", "invalid/slot", new string('a', 32) })
        {
            try
            {
                using var rejected = new PS4SaveData(invalid, 96);
                throw new Exception("Unsafe slot name accepted.");
            }
            catch (ArgumentException) { }
        }
        using (var host = new PS4Host(s => new SaveChecks(s, restore), new()
        {
            SaveDataSlot = "WindManagedTest", EnableAudio = false, StorageDirectory = "/data/PS4Host"
        })) host.Run();
        Console.WriteLine("SAVE PASS exit=0");
    }

    protected override void OnInitialize()
    {
        var data = Storage.UserData;
        if (data is not PS4SaveData) throw new Exception("Expected system storage.");
        if (!restore)
        {
            if (data.Read("slots/1.dat") != null || Registry.GetInt("score").HasValue)
                throw new Exception("Save test did not get a clean profile.");
            data.Write("slots/1.dat", "temporary value"u8);
            data.Write("slots/1.dat", "final"u8);
            Registry.SetString("label", "第一关");
            Registry.SetInt("score", 1331);
            Directory.CreateDirectory(Storage.CacheDirectory);
            File.WriteAllText(Path.Combine(Storage.CacheDirectory, "visit.txt"), "marker");
            Task.WaitAll(Enumerable.Range(0, 4).Select(i => Task.Run(() =>
                data.Write($"slots/bg{i}.dat", new byte[] { (byte)i }))).ToArray());
        }
        if (!data.Read("slots/1.dat").AsSpan().SequenceEqual("final"u8) ||
            Registry.GetInt("score") != 1331 || Registry.GetString("label") != "第一关" ||
            File.ReadAllText(Path.Combine(Storage.CacheDirectory, "visit.txt")) != "marker" ||
            File.Exists("/data/PS4Host/userdata/settings.json"))
            throw new Exception("SaveData or cache persistence failed.");
        for (int i = 0; i < 4; ++i)
            if (data.Read($"slots/bg{i}.dat") is not [var actual] || actual != i)
                throw new Exception("Concurrent save readback failed.");
        Console.WriteLine($"SAVE C# restore={restore} system slot, overwrite, UTF-8, background files and separate cache PASS");
    }

    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(new Color(10, 30, 25));
        RequestExit();
    }
}
