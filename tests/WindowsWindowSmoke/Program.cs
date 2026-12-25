using WindEngine.Graphics.Rendering;
using System.Runtime.InteropServices;
using WindEngine;
using WindEngine.Platforms.Windows;

if (args is ["--pacing", var pacingBackend, ..])
{
    PacingSmoke.Run(Enum.Parse<GraphicsBackend>(pacingBackend, true), args.Length > 2 && args[2] != "--flip" ? int.Parse(args[2]) : 2,
        args.Contains("--flip"));
    return;
}

if (args is ["--refresh"])
{
    RefreshSmoke.Run();
    return;
}

if (args is ["--selection"])
{
    GraphicsSelectionSmoke.Run();
    return;
}

if (args is ["--runtime", var runtimeBackend])
{
    RuntimeSmoke.Run(Enum.Parse<GraphicsBackend>(runtimeBackend, ignoreCase: true));
    return;
}

if (args is ["--keyboard"])
{
    TouchKeyboardSmoke.Check();
    return;
}

if (args is ["--lifecycle"] or ["--lifecycle-pacing"])
{
    LifecycleSmoke.Run(args[0] == "--lifecycle-pacing");
    return;
}

if (args is ["--audio"])
{
    AudioSmoke.Run();
    return;
}

var backend = args.Length == 0 ? GraphicsBackend.Direct3D11 : Enum.Parse<GraphicsBackend>(args[0], ignoreCase: true);
bool checkPresentedPixels = args.Contains("--pixels", StringComparer.OrdinalIgnoreCase);
GamepadMappingSmoke.Check();
TouchKeyboardSmoke.CheckGeometry();
FullscreenLayoutSmoke.Check();
var displays = WindowsHost.GetDisplays();
var startup = displays.FirstOrDefault(display => !display.IsPrimary) ?? displays.Single(display => display.IsPrimary);
var options = new WindowOptions("Window smoke", Path.Combine(Path.GetTempPath(), "WindEngineWindowSmoke"))
{
    Width = 320,
    Height = 240,
    Backend = backend,
    PreferDirect3D11FlipModel = args.Contains("--flip"),
    EnableAudio = false,
    StartupDisplayName = startup.DeviceName,
    StartFullScreen = true,
    Appearance = new() { Corners = WindowsWindowCorners.Round }
};
using var host = new WindowsHost(options);
CheckFullscreen(startup);
host.SetFullScreen(false);
var original = WindowRect();
CheckDisplaySize(startup);
if (original.Left < startup.X || original.Top < startup.Y || original.Right > startup.X + startup.Width || original.Bottom > startup.Y + startup.Height)
    throw new InvalidOperationException($"Restored window is outside the startup display: {original}");

host.ToggleFullScreen();
CheckFullscreen(startup);
foreach (var display in displays)
{
    host.SetFullScreen(true, display.DeviceName);
    CheckFullscreen(display);
}
host.SetFullScreen(true, "disconnected-display");
CheckFullscreen(displays[^1]);
host.ToggleFullScreen();
if (host.IsFullScreen || WindowRect() != original)
    throw new InvalidOperationException($"Restored {WindowRect()}, expected {original}");
foreach (var display in displays)
{
    if (!SetWindowPos(host.WindowHandle, 0, display.X + display.Width / 4, display.Y + display.Height / 4, 0, 0, 0x0015))
        throw new InvalidOperationException("Could not move the window to the next display.");
    var moved = WindowRect();
    host.SetFullScreen(true);
    CheckFullscreen(display);
    host.SetFullScreen(false);
    if (WindowRect() != moved)
        throw new InvalidOperationException($"Restored {WindowRect()}, expected {moved}");
}
Console.WriteLine($"{backend}: fullscreen, display selection and restore passed on {displays.Count} display(s).");
AppearanceSmoke.Check(host);
// --pixels samples the composed desktop. Keep this test window unobscured without activating it.
if (checkPresentedPixels && !SetWindowPos(host.WindowHandle, -1, 0, 0, 0, 0, 0x0013))
    throw new InvalidOperationException("Could not prepare the test window for desktop pixel sampling.");
host.Run(services => new MouseSmoke(services, host, checkPresentedPixels));
if (!WindowsHost.GetDisplays().SequenceEqual(displays))
    throw new InvalidOperationException("An output resolution or refresh rate changed.");
Console.WriteLine("Display modes unchanged.");

void CheckDisplaySize(WindowsDisplay display)
{
    if (host.DisplayWidth != display.Width || host.DisplayHeight != display.Height)
        throw new InvalidOperationException($"Incorrect display size for {display.DeviceName}");
}

void CheckFullscreen(WindowsDisplay display)
{
    var rect = WindowRect();
    CheckDisplaySize(display);
    if (!host.IsFullScreen || rect.Left != display.X || rect.Top != display.Y ||
        host.ClientWidth != display.Width || host.ClientHeight != display.Height)
        throw new InvalidOperationException($"Incorrect fullscreen bounds {rect} for {display}");
}

NativeRect WindowRect() => GetWindowRect(host.WindowHandle, out var rect) ? rect : throw new InvalidOperationException("GetWindowRect failed.");

[DllImport("user32.dll")]
static extern bool GetWindowRect(nint window, out NativeRect rect);
[DllImport("user32.dll")]
static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

[StructLayout(LayoutKind.Sequential)]
readonly record struct NativeRect(int Left, int Top, int Right, int Bottom);
