using System.Reflection;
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
    if (new OpenBSDHost().WindowHandle != 0 || new OpenBSDWindowOptions().Backend != GraphicsBackend.Auto)
        throw new InvalidOperationException("Wrong host defaults");
    var refresh = assembly.GetType("WindEngine.Platforms.OpenBSD.OpenBSDDisplays", true).GetMethod("Refresh", BindingFlags.Static | BindingFlags.NonPublic);
    object Rate(nuint clock, uint horizontal, uint vertical, nuint flags) =>
        refresh.Invoke(null, new object[] { clock, horizontal, vertical, flags });
    if ((double?)Rate(148500000, 2200, 1125, 0) != 60 || (double?)Rate(148500000, 2200, 1125, 0x10) != 120 ||
        (double?)Rate(148500000, 2200, 1125, 0x20) != 30 || Rate(0, 0, 0, 0) != null)
        throw new InvalidOperationException("Unexpected RandR refresh");
    Console.WriteLine("PASS OpenBSD managed asset and RandR refresh calculations");
    return;
}
var host = new OpenBSDHost(new() { Width = 128, Height = 128, EnableAudio = false, EnableMicrophone = false, VerticalSync = false });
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
