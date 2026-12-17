using System;
using System.IO;
using System.Threading.Tasks;
using WindEngine;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Gxm;
using WindEngine.Graphics.Rendering;
using WindEngine.Platforms.Vita;

try
{
    InputChecks.Run();
    int created = 0, presented = 0, closed = 0;
    var drivers = new VitaGraphicsDrivers().Register(GraphicsBackend.Gxm, owner =>
    {
        if (!owner.IsRenderThread) throw new Exception("Driver factory ran off the render thread");
        var driver = new GxmGraphicsDriver();
        created++;
        return new VitaGraphicsBackend(driver, () => { driver.Present(); presented++; },
            driver.PresentDialog, () => closed++);
    });
    using var host = new VitaHost(services => new Probe(services), new()
    {
        GraphicsBackend = GraphicsBackend.Gxm,
        EnableExternalHid = true, EnableRearTouch = true, EnableGravity = true, EnableMotion = true, EnableTouchForce = true
    }, drivers: drivers);
    try
    {
        using var unexpected = drivers.Create(host, GraphicsBackend.OpenGL);
        throw new Exception("Unregistered backend was accepted");
    }
    catch (NotSupportedException) { }
    host.Run();
    host.Dispose();
    if (created != 1 || presented == 0 || closed != 1)
        throw new Exception($"Driver lifecycle mismatch ({created}, {presented}, {closed})");
    Console.WriteLine("Vita host OK");
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine(e);
    return 1;
}

sealed class Probe(AppHostServices services) : Application(services)
{
    private int frames;
    private Task<int> worker;

    protected override void OnInitialize()
    {
        int previous = Registry.GetInt("visits") ?? 0;
        int next = previous + 1;
        var user = Storage.UserData;
        if (previous != 0 && BitConverter.ToInt32(user.Read("counter")) != previous)
            throw new Exception("Previous save mismatch");
        user.Write("counter", BitConverter.GetBytes(next));
        Registry.SetInt("visits", next);
        Registry.Flush();
        var save = new FixedSizeUserData(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "userdata", "save.bin"), 2 * 1024 * 1024);
        if (new UserDataRegistry(save).GetInt("visits") != next || BitConverter.ToInt32(save.Read("counter")) != next)
            throw new Exception("Reopened save mismatch");
        Console.WriteLine($"Vita storage visit={next} language={GetSystemLanguage()}");
        worker = Task.Run(() =>
        {
            Directory.CreateDirectory(Storage.CacheDirectory);
            var file = Path.Combine(Storage.CacheDirectory, "worker.txt");
            File.WriteAllText(file, "Vita");
            return File.ReadAllText(file).Length;
        });
    }

    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(new Color(25, 38, 60));
        if (++frames < 12 || !worker.IsCompleted) return;
        if (worker.GetAwaiter().GetResult() != 4) throw new Exception("Worker cache access failed");
        Console.WriteLine("Vita background cache OK");
        RequestExit();
    }
}
