using System;
using System.IO;
using System.Threading.Tasks;
using WindEngine;
using WindEngine.App;
using WindEngine.App.Services;
using WindEngine.App.Storage;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Gxm;
using WindEngine.Graphics.Rendering;
using WindEngine.Platforms.Vita.Homebrew;

try
{
    InputChecks.Run();
    int created = 0, presented = 0, closed = 0, dialogFrames = 0;
    var drivers = new VitaGraphicsDrivers().Register(GraphicsBackend.Gxm, owner =>
    {
        if (!owner.IsRenderThread) throw new Exception("Driver factory ran off the render thread");
        var driver = new GxmGraphicsDriver();
        created++;
        return new VitaGraphicsBackend(driver, () => { driver.Present(); presented++; },
            () =>
            {
                driver.PresentDialog();
                if (++dialogFrames == 3 && Vita.Native.sceMsgDialogAbort() < 0)
                    throw new Exception("Dialog abort failed");
                if (dialogFrames > 10) throw new Exception("Dialog remained open");
            }, () => closed++);
    });
    using var host = new VitaHost(services => new Probe(services), new()
    {
        GraphicsBackend = GraphicsBackend.Gxm,
        EnableNotifications = true, LiveAreaActivated = arg => Console.WriteLine($"LiveArea argument length={arg.Length}"),
        EnableExternalHid = true, EnableRearTouch = true, EnableGravity = true, EnableMotion = true, EnableTouchForce = true
    }, drivers: drivers);
    try
    {
        using var unexpected = drivers.Create(host, GraphicsBackend.OpenGL);
        throw new Exception("Unregistered backend was accepted");
    }
    catch (NotSupportedException) { }
    unsafe
    {
        var planes = new byte[VitaCamera.FrameBytes];
        fixed (byte* start = planes)
        {
            var info = VitaCamera.Describe(start);
            if (info.sizeIBase != 76800 || info.sizeUBase != 19200 || info.sizeVBase != 19200 ||
                info.pIBase != start || info.pUBase != start + 76800 || info.pVBase != start + 96000 ||
                (byte*)info.pVBase + info.sizeVBase != start + planes.Length) throw new Exception("Camera plane layout");
        }
        try
        {
            using var camera = host.OpenCamera((VitaCameraFacing)(-1));
            camera.TryRead(planes);
            throw new Exception("Invalid camera accepted");
        }
        catch (ArgumentOutOfRangeException) { }
    }
    Span<byte> saveData = stackalloc byte[8];
    int previousSize = host.SaveSlots.Read(1, saveData);
    if (previousSize != 0 && (previousSize != 3 || !saveData[..3].SequenceEqual("psv"u8)))
        throw new Exception("Previous system save mismatch");
    host.SaveSlots.Write(1, "longdata"u8, "Vita");
    if (host.SaveSlots.Read(1, saveData) != 8 || !saveData.SequenceEqual("longdata"u8))
        throw new Exception("Slot save mismatch");
    host.SaveSlots.Write(1, "psv"u8, "存档", "Vita", "test");
    if (host.SaveSlots.GetInfo(1) != new VitaSaveSlotInfo("存档", "Vita", "test", 3) ||
        host.SaveSlots.Read(1, saveData) != 3 || !saveData[..3].SequenceEqual("psv"u8))
        throw new Exception("Slot metadata or overwrite mismatch");
    Console.WriteLine($"Vita storage system slot OK previous={previousSize}");
    var battery = host.GetBatteryState();
    Console.WriteLine($"Vita services battery={battery.Percent} online={battery.ExternalPower} reminders={host.Application.Notifications.Delivery}");
    if (battery.Percent is < 0 or > 100) throw new Exception("Battery percentage");
    Span<char> text = stackalloc char[VitaSystem.NotificationCapacity];
    VitaSystem.FormatNotification(new("id", default, "a\0b", new string('x', text.Length - 6) + "🙂"), text);
    if (!text.StartsWith("a b\n") || text[^2] != 0 || text[^1] != 0) throw new Exception("Notification encoding");
    if (host.Application.Notifications.Delivery == NotificationDelivery.WhileRunning)
    {
        if (!host.Application.Notifications.ReplaceAsync([new("test", DateTimeOffset.UtcNow.AddHours(1), "test", "cancel")]).GetAwaiter().GetResult() ||
            !host.Application.Notifications.ReplaceAsync([]).GetAwaiter().GetResult()) throw new Exception("Notification timer");
    }
    host.KeepAwake = true;
    InputChecks.Keyboard();
    var errorDialog = host.Application.Interaction.ShowExceptionAsync("Dialog test", new Exception("Vita 弹窗"));
    host.Run();
    if (dialogFrames != 3 || !errorDialog.IsCompletedSuccessfully ||
        !File.ReadAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "last-error.txt")).Contains("Vita 弹窗"))
        throw new Exception($"Error dialog lifecycle ({dialogFrames})");
    Console.WriteLine("Vita services dialog closed and log saved");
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
