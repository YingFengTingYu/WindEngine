using WindEngine.Input;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.OpenGL;
using WindEngine.Graphics.Rendering;
using WindEngine;
using WindEngine.Platforms.Linux;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;

if (args is ["--portal-file-smoke"])
{
    LinuxDesktopSmoke.PortalFiles().GetAwaiter().GetResult();
    return;
}
if (args is ["--notify-smoke"])
{
    LinuxDesktopSmoke.Notifications().GetAwaiter().GetResult();
    return;
}
if (args is ["--gtk-error-smoke"])
{
    LinuxDesktopSmoke.ErrorDialog().GetAwaiter().GetResult();
    return;
}

if (args is ["--accessibility-x11"] or ["--accessibility-wayland"])
{
    LinuxAccessibilitySmoke.Run(args[0] == "--accessibility-x11" ? LinuxWindowSystem.X11 : LinuxWindowSystem.Wayland);
    return;
}
if (args is ["--speech-smoke", var port])
{
    LinuxAccessibilitySmoke.RunSpeech(int.Parse(port));
    return;
}

if (args is ["--graphics-auto", var windowSystem, var expected])
{
    GraphicsAutoSmoke.Run(Enum.Parse<LinuxWindowSystem>(windowSystem), Enum.Parse<GraphicsBackend>(expected));
    return;
}

if (args is ["--profile-smoke"])
{
    LinuxProfileSmoke.Run();
    return;
}

if (args is ["--native-abi", var manifest])
{
    LinuxAbiSmoke.Run(manifest);
    return;
}

if (args is ["--evdev-fixture", var fixture])
{
    EvdevSmoke.Run(fixture);
    return;
}

if (args is ["--pulse-smoke"] or ["--pulse-route-smoke"])
{
    PulseSmoke.Run(interactive: args[0] == "--pulse-route-smoke");
    return;
}

if (args is ["--mic-smoke"] or ["--mic-failure"])
{
    MicrophoneSmoke.Run(args[0] == "--mic-failure");
    return;
}

if (args is ["--desktop-link", var url])
{
    var interaction = LinuxDesktopInteraction.Create();
    if (!interaction.OpenUrlAsync(new Uri(url)).GetAwaiter().GetResult())
        throw new InvalidOperationException("The desktop did not accept the browser URL.");
    return;
}

if (args is ["--x11-large-clipboard"])
{
    new LinuxHost(new LinuxWindowOptions { Title = "WindEngine Native Linux Smoke", ApplicationId = "wind-large-copy",
        Width = 320, Height = 200, EnableAudio = false }).Run(services => new X11LargeClipboardSmoke(services));
    return;
}

if (args is ["--x11-touch-fixture", var xiFixture])
{
    X11TouchSmoke.Run(xiFixture);
    return;
}

if (args is ["--x11-layout"])
{
    new LinuxHost(new LinuxWindowOptions { Title = "WindEngine Native Linux Smoke", ApplicationId = "wind-layout-smoke",
        Width = 320, Height = 200, EnableAudio = false }).Run(services => new X11LayoutSmoke(services));
    return;
}

if (args is ["--wayland-typing"])
{
    WaylandEglSmoke.RunTyping();
    return;
}

if (args is ["--wayland-fractional"] or ["--wayland-fractional-vk"])
{
    WaylandEglSmoke.RunFractional(args[0].EndsWith("-vk", StringComparison.Ordinal));
    return;
}

if (args is ["--wayland-scale"] or ["--wayland-scale-vk"])
{
    WaylandEglSmoke.RunScale(args[0] == "--wayland-scale-vk");
    return;
}

if (args is ["--wayland-ime"])
{
    WaylandEglSmoke.RunIme();
    return;
}

if (args is ["--wayland-clipboard"])
{
    WaylandEglSmoke.RunClipboard();
    return;
}

if (args is ["--wayland-host"] or ["--wayland-host-gl"] or ["--wayland-host-vk"] or ["--wayland-host-auto-vk"] or ["--wayland-appearance"])
{
    WaylandEglSmoke.RunHost(args[0] switch
    {
        "--wayland-host-vk" => GraphicsBackend.Vulkan,
        "--wayland-host-auto-vk" => GraphicsBackend.Auto,
        "--wayland-host-gl" => GraphicsBackend.OpenGL,
        _ => GraphicsBackend.OpenGLES
    }, args[0] == "--wayland-appearance");
    return;
}

if (args is ["--wayland-window-smoke"] or ["--wayland-no-shell"] or ["--wayland-egl-smoke"] or ["--wayland-gl-smoke"] or ["--wayland-display", _])
{
    bool missingShell = args[0] == "--wayland-no-shell";
    try
    {
        using var window = new WaylandWindow(new LinuxWindowOptions
        {
            Title = "WindEngine 窗口", ApplicationId = "org.windengine.smoke",
            Width = 320, Height = 200, StartFullScreen = true,
            StartupDisplayName = args is ["--wayland-display", var name] ? name : null
        });
        if (args is ["--wayland-display", _])
        {
            var displays = window.GetDisplays();
            var scaled = displays.Single(item => item.DeviceName == "fixture-2x");
            var normal = displays.Single(item => item.DeviceName == "fixture-1x");
            if (displays.Count != 2 || scaled.Description != "Fixture output 2" ||
                scaled.CurrentMode != new LinuxDisplayMode(1920, 1080, 59.94) ||
                normal.CurrentMode.RefreshRate != null || scaled.X != null || scaled.Y != null ||
                scaled.IsPrimary != null || !scaled.Modes.Contains(scaled.CurrentMode))
                throw new InvalidOperationException("Wayland output metadata did not match the two advertised outputs.");
            Console.WriteLine("PASS client: two output names, exact 59.94 Hz, unknown refresh and non-global coordinates");
        }
        if (missingShell || !window.Configured || !window.FullScreen || !window.Activated ||
            window.Width != 320 || window.Height != 200)
            throw new InvalidOperationException("Invalid initial configure or size fallback.");
        using var egl = args[0] is "--wayland-egl-smoke" or "--wayland-gl-smoke"
            ? new WaylandEglWindow(window, args[0] == "--wayland-gl-smoke", false, false) : null;
        if (egl != null) WaylandEglSmoke.Draw(egl, 320, 200);
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (window.Width != 640 && timer.ElapsedMilliseconds < 3000) window.Pump(100);
        if (window.Width != 640 || window.Height != 480 || !window.FullScreen)
            throw new InvalidOperationException("Invalid Wayland resize or fullscreen state.");
        if (egl != null)
        {
            if (!egl.Resize(window.Width, window.Height))
                throw new InvalidOperationException("Wayland drawable did not resize.");
            WaylandEglSmoke.Draw(egl, 640, 480);
        }
        window.SetFullScreen(false);
        while (!window.CloseRequested && timer.ElapsedMilliseconds < 3000) window.Pump(100);
        if (!window.CloseRequested || window.FullScreen || window.Width != 320 || window.Height != 200)
            throw new InvalidOperationException("Invalid Wayland restore or close.");
        Console.WriteLine("PASS client: 320x200 fallback -> 640x480 fullscreen -> 320x200 window, compositor close");
    }
    catch (PlatformNotSupportedException e) when (missingShell && e.Message.Contains("xdg_wm_base"))
    {
        Console.WriteLine("PASS client: compositor without xdg_wm_base rejected");
    }
    return;
}

bool appearanceSmoke = args is ["--appearance-smoke"];
bool pacingSmoke = args is ["--pacing-smoke"];
bool followDisplay = args.Contains("--follow-display");
bool desktopGl = args.Contains("--desktop-gl");
bool vulkan = args.Contains("--vulkan");
bool gles2Smoke = args.Contains("--gles2-smoke");
bool monitorSmoke = args is ["--monitor-smoke"];
string startupOutput = args is ["--x11-displays", var displayName] ? displayName : null;
bool fullScreenSmoke = args.Contains("--fullscreen-smoke") || startupOutput != null;
var host = new LinuxHost(new LinuxWindowOptions
{
    Title = appearanceSmoke ? "WindEngine 窗口" : "WindEngine Native Linux Smoke",
    ApplicationId = "windengine-linux-smoke",
    Width = 320,
    Height = 200,
    EnableAudio = !appearanceSmoke && !followDisplay && args is not ["--text-smoke"],
    FramePacing = pacingSmoke ? new FramePacingOptions(24, 7, false) : null,
    VerticalSync = pacingSmoke,
    StartFullScreen = fullScreenSmoke, StartupDisplayName = startupOutput,
    AllowGles2Fallback = !args.Contains("--gles3-required"),
    Backend = vulkan ? GraphicsBackend.Vulkan : desktopGl ? GraphicsBackend.OpenGL
        : gles2Smoke || args.Contains("--gles3-required") ? GraphicsBackend.OpenGLES : GraphicsBackend.Auto
});
host.Run(services =>
{
    if (gles2Smoke)
    {
        if (services.Graphics is not OpenGLESGraphicsDriver driver || driver.RenderEffectApiVersion != 200)
            throw new InvalidOperationException("Expected an actual OpenGL ES 2 context renderer.");
        Console.WriteLine("gles2:verified");
    }
    if ((vulkan || args.Contains("--auto-vulkan")) && services.Graphics.GetType().Name != "VulkanGraphicsDriver")
        throw new InvalidOperationException("Explicit Vulkan selected a different renderer.");
    if (desktopGl && services.Graphics.GetType().Name != "OpenGLGraphicsDriver")
        throw new InvalidOperationException("Explicit desktop GL selected a different renderer.");
    if (appearanceSmoke)
    {
        host.SetIcon(AppearanceSmoke.Png, 2, 2);
        return new AppearanceSmoke(services, services.SetCursor);
    }
    if (startupOutput != null)
    {
        var outputs = host.GetDisplays().ToDictionary(item => item.DeviceName);
        if (outputs.Count != 2 || !outputs.TryGetValue("DUMMY0", out var left) ||
            !outputs.TryGetValue("DUMMY1", out var right) || left.X != 0 || right.X != 800 ||
            left.CurrentMode.Width != 800 || right.CurrentMode.Height != 600 ||
            right.CurrentMode.RefreshRate is not double hz || Math.Abs(hz - 60) > 0.5 ||
            !right.Modes.Contains(right.CurrentMode))
            throw new InvalidOperationException("RandR outputs and mode metadata differ from the test setup.");
        Console.WriteLine("PASS client: two RandR outputs and current mode refresh");
    }
    if (followDisplay) return new FollowDisplaySmoke(services);
    if (monitorSmoke) return new MonitorSmoke(services);
    if (fullScreenSmoke) return new FullScreenSmoke(services, host);
    if (pacingSmoke)
    {
        if (host.VerticalSync) throw new InvalidOperationException("Explicit pacing must override legacy vsync.");
        return new PacingSmoke(services);
    }
    return args is ["--text-smoke"] ? new TextSmoke(services) : new Smoke(services);
});

sealed class Smoke(AppHostServices services) : Application(services)
{
    private bool key, click, scroll, outsideDrag, outsideRelease;
    protected override void OnUpdate(TimeSpan step)
    {
        if (UI.Services.KeyDown['A'] != key)
        {
            key = UI.Services.KeyDown['A'];
            Console.WriteLine(key ? "key-down" : "key-up");
        }
        if (!click && Input.Mouse.LeftButton == InputButtonState.Pressed && Input.Mouse.Position.X == 43 && Input.Mouse.Position.Y == 67)
        {
            click = true;
            Console.WriteLine("mouse");
        }
        if (click && !outsideDrag && Input.Mouse.LeftButton == InputButtonState.Pressed &&
            Input.Mouse.Position is { X: 475, Y: 310 })
        {
            outsideDrag = true;
            Console.WriteLine("outside-drag");
        }
        if (outsideDrag && !outsideRelease && Input.Mouse.LeftButton == InputButtonState.Released &&
            Input.Mouse.Position is { X: 475, Y: 310 })
        {
            outsideRelease = true;
            Console.WriteLine("outside-release");
        }
        if (!scroll && Input.Mouse.ScrollWheelValue == InputMouseState.WheelDeltaPerStep)
        {
            scroll = true;
            Console.WriteLine("scroll");
        }
    }
    protected override void OnResize() => Console.WriteLine($"size:{Render.ScreenWidth}x{Render.ScreenHeight}");
    protected override void OnDraw(DrawingContext graphics, double interpolation) => graphics.Clear(new Color(26, 72, 94));
    protected override void OnDispose() => Console.WriteLine("closed");
}

sealed class TextSmoke(AppHostServices services) : Application(services)
{
    protected override void OnInitialize()
    {
        var field = new UiTextInputNode { Font = Fonts.Create(20) };
        field.TextChanged += (_, text) => Console.WriteLine($"text:{text}");
        UI.Services.TextInput.TextComposition += (_, e) =>
            Console.WriteLine($"preedit:{e.SelectionStart}:{e.Text}");
        var root = new UiRoot(field) { UpdateWithManager = true };
        UI.AddRoot(root);
        UI.SetFocusedRoot(root);
        root.InputRouter.SetFocus(field);
        Console.WriteLine("editor-ready");
    }

    protected override void OnActiveChanged(bool active) => Console.WriteLine(active ? "focus-in" : "focus-out");
    protected override void OnDraw(DrawingContext graphics, double interpolation) => graphics.Clear(new Color(26, 72, 94));
}

sealed class AppearanceSmoke(AppHostServices services, Action<CursorRequest> apply) : Application(services)
{
    internal static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAFUlEQVR4nGP4z8DwHwgbGIA0CDAAAEPTCHnJFRwPAAAAAElFTkSuQmCC");

    protected override void OnInitialize()
    {
        Cursor.SetSystem(MouseCursorType.Normal);
        Input.EventReceived += entry =>
        {
            if (entry.Kind != InputEventKind.Keyboard) return;
            if (!entry.KeyboardState.IsKeyUp(KeyCode.F1)) Cursor.SetSystem(MouseCursorType.Link);
            if (!entry.KeyboardState.IsKeyUp(KeyCode.F2)) Cursor.SetSystem(MouseCursorType.Text);
            if (!entry.KeyboardState.IsKeyUp(KeyCode.F3)) apply(new(MouseCursorType.Normal, Png, 2, 2, 1, 0));
            if (!entry.KeyboardState.IsKeyUp(KeyCode.F4)) apply(new(MouseCursorType.Link, Png, 1, 2, 0, 0));
        };
    }
    protected override void OnDraw(DrawingContext graphics, double interpolation) => graphics.Clear(new Color(26, 72, 94));
}

sealed class FollowDisplaySmoke(AppHostServices services) : Application(services)
{
    private readonly System.Diagnostics.Stopwatch clock = new();
    private int draws;
    private double? lastRate;

    protected override void OnInitialize()
    {
        var selection = new X11Monitors.Selection(-80, 100, 200, 300);
        if (!selection.Consider(-1920, 0, 1920, 1080, true) || !selection.Consider(0, 0, 1080, 1920, false) ||
            selection.Consider(-1920, 0, 1920, 1080, true) || selection.Best?.X != 0)
            throw new InvalidOperationException("Largest window overlap should win over primary.");
        Presentation.Request(new(RenderRate.FollowDisplay, PresentMode.Synced, BackgroundPolicy.Limit(1000)));
    }

    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(Color.Black);
        var status = Presentation.Status;
        if (status.Source != PacingSource.Software || status.RateLimit is not double limit ||
            status.State == PresentationState.Failed || limit != (status.RefreshRate ?? 60) ||
            status.RefreshRate == null && status.State != PresentationState.Constrained)
            throw new InvalidOperationException(status.ToString());
        if (!clock.IsRunning || lastRate != status.RefreshRate)
        {
            lastRate = status.RefreshRate;
            Console.WriteLine(FormattableString.Invariant($"refresh:{lastRate:F2}"));
            draws = 0;
            clock.Restart();
            return;
        }
        ++draws;
        double seconds = clock.Elapsed.TotalSeconds;
        if (seconds < 2) return;
        if (draws > limit * seconds + 2)
            throw new InvalidOperationException($"Runaway FollowDisplay: {draws / seconds:F2} fps, limit {limit}");
        Console.WriteLine($"PASS X11 FollowDisplay: {draws / seconds:F2} fps, {status}");
        RequestExit();
    }
}

sealed class PacingSmoke(AppHostServices services) : Application(services)
{
    private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    private int callbacks;
    protected override void OnInitialize()
    {
        RunWhenInactive = true;
        _ = Task.Run(async () =>
        {
            while (Loop.TryPost(() =>
            {
                if (++callbacks % 20 == 0) Console.WriteLine($"wake:{callbacks}");
            }))
                await Task.Delay(3).ConfigureAwait(false);
        });
    }

    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(new Color(26, 72, 94));
        Console.WriteLine($"frame:{(IsActive ? 1 : 0)}:{clock.ElapsedMilliseconds}");
    }
}

sealed class MonitorSmoke(AppHostServices services) : Application(services)
{
    private (int Width, int Height) previous;
    protected override void OnUpdate(TimeSpan step)
    {
        var current = (Render.GraphicsDriver.DisplayWidth, Render.GraphicsDriver.DisplayHeight);
        if (current == previous) return;
        previous = current;
        Console.WriteLine($"monitor:{current.DisplayWidth}x{current.DisplayHeight}");
    }
    protected override void OnDraw(DrawingContext graphics, double interpolation) => graphics.Clear(new Color(26, 72, 94));
}

sealed class FullScreenSmoke(AppHostServices services, LinuxHost host) : Application(services)
{
    private bool f11;
    protected override void OnInitialize()
    {
        if (!host.CanToggleFullScreen) throw new InvalidOperationException("This smoke requires an EWMH-capable X11 WM.");
        Input.EventReceived += state =>
        {
            if (state.Kind != InputEventKind.Keyboard) return;
            bool held = !state.KeyboardState.IsKeyUp(KeyCode.F11);
            if (held && !f11) host.ToggleFullScreen();
            f11 = held;
        };
    }
    protected override void OnResize() => Console.WriteLine($"size:{Render.ScreenWidth}x{Render.ScreenHeight}");
    protected override void OnDraw(DrawingContext graphics, double interpolation) => graphics.Clear(new Color(26, 72, 94));
}


sealed class X11LayoutSmoke(AppHostServices services) : Application(services)
{
    private readonly KeyCode[] keys = [(KeyCode)'Y', (KeyCode)'Z', KeyCode.End, KeyCode.Numpad1];
    private readonly HashSet<KeyCode> seen = [];
    protected override void OnInitialize()
    {
        UI.Services.TextInput.TextInput += (_, e) => Console.WriteLine("commit:" + e.Text);
        UI.Services.TextInput.StartTextInput(TextInputState.CreateEmpty());
    }
    protected override void OnUpdate(TimeSpan step)
    {
        foreach (var code in keys)
            if (UI.Services.KeyDown[(int)code] && seen.Add(code)) Console.WriteLine("logical:" + (int)code);
    }
    protected override void OnDraw(DrawingContext graphics, double interpolation) => graphics.Clear(new Color(26, 72, 94));
}


sealed class X11LargeClipboardSmoke(AppHostServices services) : Application(services)
{
    protected override void OnInitialize()
    {
        ((IClipboardHandler)UI.Services.TextInput).SetClipboardText(string.Concat(Enumerable.Repeat("庄🌱z", 20000)));
    }
    protected override void OnDraw(DrawingContext graphics, double interpolation) => graphics.Clear(new Color(26, 72, 94));
}
