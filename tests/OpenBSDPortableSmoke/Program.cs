using System.Diagnostics;
using System.Reflection;
using WindEngine.App.Services;
using WindEngine.Audio;
using WindEngine.Audio.Devices;
using WindEngine.Input;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using WindEngine;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Platforms.OpenBSD;

var assembly = typeof(OpenBSDHost).Assembly;
if (assembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName != ".NETStandard,Version=v2.1")
    throw new InvalidOperationException("Wrong OpenBSD asset.");
if (args is ["--abi"])
{
    void Layout(string container, string type, params string[] fields)
    {
        Type nested = assembly.GetType("WindEngine.Platforms.OpenBSD." + container, true).GetNestedType(type, BindingFlags.NonPublic);
        Console.WriteLine(type + "=" + Marshal.SizeOf(nested));
        foreach (var field in fields) Console.WriteLine(type + "." + field + "=" + Marshal.OffsetOf(nested, field).ToInt64());
    }
    Layout("X11GraphicsSession", "VisualInfo", "Id", "RedMask");
    Layout("X11GraphicsSession", "WindowAttributes", "EventMask", "Colormap");
    Layout("X11GraphicsSession", "WindowInfo", "Visual", "Screen");
    Layout("Audio.Sndio", "Parameters", "RecordChannels", "AppBuffer");
    Layout("Audio.Sndio", "PollDescriptor", "Returned");
    Layout("OpenBSDDisplays", "ModeInfo", "Flags");
    Layout("OpenBSDDisplays", "ScreenResources");
    Layout("OpenBSDDisplays", "OutputInfo", "Modes");
    Layout("OpenBSDDisplays", "CrtcInfo", "Mode");
    Layout("X11", "SizeHints", "X", "Y");
    Layout("UjoyGamepads", "HidItem", "Usage", "Position", "Next");
    return;
}
if (args is ["--displays"])
{
    var displays = OpenBSDHost.GetDisplays();
    if (displays.Count == 0 || displays.Any(d => d.Width <= 0 || d.Height <= 0))
        throw new InvalidOperationException("No valid X11 display");
    foreach (var d in displays) Console.WriteLine($"{d.DeviceName}: {d.Width}x{d.Height}+{d.X}+{d.Y} @ {d.RefreshRate?.ToString("0.###") ?? "unknown"} Hz");
    return;
}
if (args is ["--managed"])
{
    if (Assembly.GetEntryAssembly().GetManifestResourceInfo("WindEngine.AppIcon.png") == null)
        throw new InvalidOperationException("Missing embedded window icon");
    if (new OpenBSDHost().WindowHandle != 0 || new OpenBSDWindowOptions().Backend != GraphicsBackend.Auto)
        throw new InvalidOperationException("Wrong host defaults");
    var refresh = assembly.GetType("WindEngine.Platforms.OpenBSD.OpenBSDDisplays", true).GetMethod("Refresh", BindingFlags.Static | BindingFlags.NonPublic);
    object Rate(nuint clock, uint horizontal, uint vertical, nuint flags) =>
        refresh.Invoke(null, new object[] { clock, horizontal, vertical, flags });
    if ((double?)Rate(148500000, 2200, 1125, 0) != 60 || (double?)Rate(148500000, 2200, 1125, 0x10) != 120 ||
        (double?)Rate(148500000, 2200, 1125, 0x20) != 30 || Rate(0, 0, 0, 0) != null)
        throw new InvalidOperationException("Unexpected RandR refresh");
    var hid = assembly.GetType("WindEngine.Platforms.OpenBSD.UjoyGamepads", true);
    var hat = hid.GetMethod("Hat", BindingFlags.Static | BindingFlags.NonPublic);
    if ((InputGamePadButtons)hat.Invoke(null, new object[] { 7 }) != (InputGamePadButtons.DPadUp | InputGamePadButtons.DPadLeft) ||
        (InputGamePadButtons)hat.Invoke(null, new object[] { 8 }) != InputGamePadButtons.None)
        throw new InvalidOperationException("Unexpected HID rocker values.");
    if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS")))
    {
        var notices = assembly.GetType("WindEngine.Platforms.OpenBSD.OpenBSDNotifications", true);
        var ctor = notices.GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(string) }, null);
        using var live = (IDisposable)ctor.Invoke(new object[] { "smoke" });
        var api = (SystemNotifications)notices.GetProperty("Api", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(live);
        if (api.Delivery != NotificationDelivery.Unavailable) throw new InvalidOperationException("Notification session unavailable");
    }
    Console.WriteLine("PASS OpenBSD managed asset, RandR refresh, HID rocker and no-session fallback");
    return;
}
if (args is ["--audio"])
{
    var device = (IAudioDevice)assembly.GetType("WindEngine.Platforms.OpenBSD.Audio.SndioPlayback", true)
        .GetMethod("TryCreate", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null)
        ?? throw new InvalidOperationException("sndio playback is unavailable.");
    using var cleanup = (IDisposable)device;
    using var audio = new AudioService(device);
    using var wav = new MemoryStream();
    using var writer = new BinaryWriter(wav);
    const int rate = 48000, samples = rate * 2;
    writer.Write(0x46464952u); writer.Write(36 + samples * 2); writer.Write(0x45564157u);
    writer.Write(0x20746D66u); writer.Write(16); writer.Write((short)1); writer.Write((short)1);
    writer.Write(rate); writer.Write(rate * 2); writer.Write((short)2); writer.Write((short)16);
    writer.Write(0x61746164u); writer.Write(samples * 2);
    for (int i = 0; i < samples; i++) writer.Write((short)(Math.Sin(2 * Math.PI * 440 * i / rate) * 8192));
    writer.Flush();
    using var tone = audio.LoadSound(wav.ToArray());
    using var voice = tone.CreateInstance();
    if (!voice.Play(false)) throw new InvalidOperationException("Could not start the test tone.");
    var clock = Stopwatch.StartNew();
    while (clock.ElapsedMilliseconds < 3500 && voice.GetSoundPosition() < rate)
    {
        audio.Update();
        Thread.Sleep(12);
    }
    if (voice.GetSoundPosition() < rate) throw new InvalidOperationException("sndio did not consume half a second of test PCM.");
    Console.WriteLine("PASS sndio mixer produced PCM; physical output not tested");
    return;
}
if (args is ["--capture"])
{
    var task = (Task<IMicrophoneCapture>)assembly.GetType("WindEngine.Platforms.OpenBSD.Audio.SndioMicrophone", true)
        .GetMethod("OpenAsync", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
    using var microphone = task.GetAwaiter().GetResult();
    short[] samples = new short[1024];
    var clock = Stopwatch.StartNew();
    int total = 0, peak = 0;
    while (clock.ElapsedMilliseconds < 3000 && total < microphone.SampleRate / 2)
    {
        int read = microphone.Read(samples);
        for (int i = 0; i < read; i++) peak = Math.Max(peak, Math.Abs((int)samples[i]));
        total += read;
        if (read == 0) Thread.Sleep(12);
    }
    if (total == 0) throw new InvalidOperationException("sndio did not return capture PCM.");
    Console.WriteLine($"sndio capture: {total} PCM16 mono frames at {microphone.SampleRate} Hz; peak={peak}");
    if (peak == 0) Console.WriteLine("All samples are zero; input signal is not verified.");
    return;
}
var host = new OpenBSDHost(new()
{
    Title = WindEngine.Generated.AppInfo.Title, ApplicationId = WindEngine.Generated.AppInfo.Id,
    Width = 128, Height = 128, EnableAudio = false, EnableMicrophone = false, VerticalSync = false
});
host.Run(services => new Smoke(services));
if (host.ActiveGraphicsBackend != GraphicsBackend.OpenGL) throw new InvalidOperationException("Wrong GLX backend");
Console.WriteLine("PASS OpenBSD X11/GLX draw, readback, present and exit");

sealed class Smoke(AppHostServices services) : Application(services)
{
    private int frames;
    protected override void OnInitialize() => RunWhenInactive = true;
    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(new Color(26, 72, 94));
        if (++frames != 4) return;
        using var target = Render.CreateSceneRenderTarget(16, 16);
        using (var scope = Render.BorrowGraphics(target)) scope.Graphics.Clear(new Color(26, 72, 94));
        int[] pixels = new int[256];
        Render.GraphicsDriver.GetImageData(target, pixels);
        if (pixels[128] != unchecked((int)0xFF5E481A)) throw new InvalidOperationException("Unexpected RGBA pixel");
        RequestExit();
    }
}
