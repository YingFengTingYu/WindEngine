using System.Runtime.InteropServices;
using WindEngine.Platforms.Linux.Notifications;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Audio.Decoding;
using WindEngine.Platforms.Linux.Audio;
using WindEngine.Graphics.Rendering;
using System.Diagnostics;
using System.Globalization;

namespace WindEngine.Platforms.Linux;

public enum LinuxWindowSystem
{
    X11,
    Wayland
}

public sealed record LinuxWindowOptions
{
    public string Title { get; init; } = "WindEngine";
    public string ApplicationId { get; init; } = "windengine";
    public string? StorageDirectory { get; init; }
    public string? CacheRoot { get; init; }
    public int Width { get; init; } = 1280;
    public int Height { get; init; } = 720;
    public bool VerticalSync { get; init; } = true;
    /// <summary>Explicit presentation policy. If omitted, VerticalSync uses the legacy option.</summary>
    public FramePacingOptions? FramePacing { get; init; }
    /// <summary>Native window protocol. X11 remains the default, including under XWayland.</summary>
    public LinuxWindowSystem WindowSystem { get; init; }
    public GraphicsBackend Backend { get; init; } = GraphicsBackend.Auto;
    public bool StartFullScreen { get; init; }
    /// <summary>Optional session output name for startup fullscreen. A missing name uses the default output.</summary>
    public string? StartupDisplayName { get; init; }
    public bool AllowGles2Fallback { get; init; } = true;
    public bool EnableAudio { get; init; } = true;
    public bool EnableMicrophone { get; init; } = true;
    public MusicDecoderRegistry? MusicDecoders { get; init; }
}

/// <summary>Single-window native Linux desktop host. Owns the native window, graphics presentation and engine loop on the calling thread.</summary>
public sealed unsafe partial class LinuxHost(LinuxWindowOptions? options = null) : IGraphicsDriverHost
{
    private readonly LinuxWindowOptions options = options ?? new();
    private readonly X11Input input = new();
    private nint display;
    private nuint window, root, wmProtocols, wmDelete, netSupported, netState, netFullscreen, atomType;
    private int screen, width, height, nativeWidth, nativeHeight, running;
    private bool mappingStarted, mapped, focused, close, detectableRepeat;
    private AppLoop loop;
    private X11WindowAppearance appearance;
    private X11Monitors monitors;

    internal string ActivePortalParent => wayland?.PortalParent;
    public nint WindowHandle => wayland?.Surface ?? unchecked((nint)window);
    public int BackBufferWidth => width;
    public int BackBufferHeight => height;
    public int DisplayWidth => wayland?.DisplayWidth ?? monitors?.DisplaySize(nativeWidth, nativeHeight).Width ?? width;
    public int DisplayHeight => wayland?.DisplayHeight ?? monitors?.DisplaySize(nativeWidth, nativeHeight).Height ?? height;
    public FramePacingOptions FramePacing { get; } = options?.FramePacing ?? new(VerticalSync: options?.VerticalSync ?? true);
    public bool VerticalSync => FramePacing.VerticalSync;
    public GraphicsBackend ActiveGraphicsBackend { get; private set; }
    public bool IsRenderThread => loop?.CheckAccess() == true;
    public bool CanToggleFullScreen => wayland != null || (display != 0 && HasAtom(root, netSupported, netFullscreen));
    public bool IsFullScreen => wayland?.FullScreen ?? (display != 0 && window != 0 && HasAtom(window, netState, netFullscreen));

    public void Run(Func<AppHostServices, Application> createApp)
    {
        BclCompat.ThrowIfNull(createApp);
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) throw new PlatformNotSupportedException("The native Linux host requires Linux.");
        BclCompat.ThrowIfNegativeOrZero(options.Width);
        BclCompat.ThrowIfNegativeOrZero(options.Height);
        FramePacing.Validate();
        if (options.Backend is not (GraphicsBackend.Auto or GraphicsBackend.OpenGLES or GraphicsBackend.OpenGL or GraphicsBackend.Vulkan))
            throw new PlatformNotSupportedException($"DrawingContext backend {options.Backend} is not available from the native Linux host.");
        if (options.WindowSystem is not (LinuxWindowSystem.X11 or LinuxWindowSystem.Wayland))
            throw new ArgumentOutOfRangeException(nameof(options.WindowSystem));
        if (Interlocked.Exchange(ref running, 1) != 0) throw new InvalidOperationException("Use one Run per LinuxHost.");
        try
        {
            if (options.WindowSystem == LinuxWindowSystem.Wayland) RunWayland(createApp);
            else RunCore(createApp);
        }
        catch (Exception error) when (options.WindowSystem == LinuxWindowSystem.Wayland &&
            error is DllNotFoundException or EntryPointNotFoundException)
        {
            string libraries = options.Backend == GraphicsBackend.Vulkan ? "Wayland client and Vulkan"
                : "Wayland client, Wayland EGL and selected OpenGL";
            throw new PlatformNotSupportedException($"The native Wayland host requires the system {libraries} libraries.", error);
        }
        catch (DllNotFoundException error)
        {
            string libraries = options.Backend switch
            {
                GraphicsBackend.OpenGL => "X11, EGL, and OpenGL",
                GraphicsBackend.Vulkan => "X11 and Vulkan",
                _ => "X11, EGL, and OpenGL ES"
            };
            throw new PlatformNotSupportedException($"The native Linux host needs the system's {libraries} libraries.", error);
        }
        finally
        {
            input.Dispose();
            wayland = null;
            appearance = null;
            monitors = null;
            loop = null;
            if (display != 0)
            {
                if (window != 0) X11.XDestroyWindow(display, window);
                X11.XCloseDisplay(display);
                display = 0;
                window = 0;
            }
        }
    }

    private void RunCore(Func<AppHostServices, Application> createApp)
    {
        // Vulkan implementations may access this Display on their presentation workers.
        bool threadSafeXlib = X11.XInitThreads() != 0;
        display = X11.XOpenDisplay(0);
        if (display == 0) throw new InvalidOperationException("Cannot open X11 DISPLAY. An X11 or XWayland session is required.");
        screen = X11.XDefaultScreen(display);
        root = X11.XRootWindow(display, screen);
        width = nativeWidth = options.Width;
        height = nativeHeight = options.Height;
        var preferred = options.StartFullScreen && !string.IsNullOrEmpty(options.StartupDisplayName)
            ? X11Displays.Enumerate(display, root, screen).FirstOrDefault(item =>
                string.Equals(item.DeviceName, options.StartupDisplayName, StringComparison.Ordinal))
            : null;
        window = X11.XCreateSimpleWindow(display, root, preferred?.X ?? 0, preferred?.Y ?? 0,
            (uint)width, (uint)height, 0, 0, 0);
        if (window == 0) throw new InvalidOperationException("Cannot create an X11 window.");
        if (preferred is { X: int x, Y: int y }) X11.SetStartupPosition(display, window, x, y);
        monitors = new X11Monitors(display, root, window, screen);
        wmProtocols = X11.XInternAtom(display, "WM_PROTOCOLS", 0);
        wmDelete = X11.XInternAtom(display, "WM_DELETE_WINDOW", 0);
        netSupported = X11.XInternAtom(display, "_NET_SUPPORTED", 0);
        netState = X11.XInternAtom(display, "_NET_WM_STATE", 0);
        netFullscreen = X11.XInternAtom(display, "_NET_WM_STATE_FULLSCREEN", 0);
        atomType = X11.XInternAtom(display, "ATOM", 0);
        X11.XSetWMProtocols(display, window, in wmDelete, 1);
        using var windowAppearance = new X11WindowAppearance(display, window);
        appearance = windowAppearance;
        windowAppearance.SetTitle(options.Title);
        WindEngine.App.DesktopAppIcon.Apply(windowAppearance.SetIcon);
        X11.XSelectInput(display, window, X11.EventMask);
        var touch = X11Touch.TryCreate(display, root, window, input);
        using var clipboard = new X11Clipboard(display, window, root);
        using var textInput = new X11TextInput(display, window, clipboard);
        input.Text = textInput;
        detectableRepeat = X11.XkbSetDetectableAutoRepeat(display, 1, out int supported) != 0 && supported != 0;

        using var wake = new AutoResetEvent(false);
        using var ownerLoop = new AppLoop(() => wake.Set());
        loop = ownerLoop;
        if (options.StartFullScreen) SetFullScreen(true);
        var (storage, registry) = CreateProfile();
        using var graphics = LinuxGraphicsSelection.Create(options.Backend, registry.GetString("graphics.backend"), backend =>
        {
            if (backend == GraphicsBackend.Vulkan && !threadSafeXlib)
                throw new PlatformNotSupportedException("Vulkan X11 presentation needs a thread-safe Xlib.");
            return X11GraphicsSession.Create(this, backend, display, window,
                X11.XVisualIDFromVisual(X11.XDefaultVisual(display, screen)), options.AllowGles2Fallback);
        }, out var selected);
        ActiveGraphicsBackend = selected;
        using var notifications = LinuxNotifications.Create(options.Title, ((DirectoryUserData)storage.UserData).DirectoryPath);
        using var audio = options.EnableAudio ? PulsePlayback.TryCreate(options.Title) : null;
        using var app = AppHostServices.Create(createApp, new AppHostServices(graphics.Driver, input,
            registry, windowAppearance.SetCursor)
        {
            TextInput = textInput,
            Audio = audio,
            MusicDecoders = options.MusicDecoders,
            Loop = ownerLoop,
            Storage = storage,
            Notifications = notifications,
            OpenMicrophoneAsync = options.EnableMicrophone && PulseMicrophone.IsAvailable()
                ? () => PulseMicrophone.OpenAsync(options.Title) : null,
            SystemLanguageProvider = static () => CultureInfo.CurrentUICulture.Name,
            Speech = new(static () => SpeechDispatcherAccessibility.IsSupported,
                static _ => SpeechDispatcherAccessibility.GetVoicesAsync(), SpeechDispatcherAccessibility.CreateOutput),
            Interaction = LinuxDesktopInteraction.Create(ownerLoop, $"x11:{window:x}"),
            ResourceFilesWorkerSafe = true
        });
        app.Resize(width, height, options.Width, options.Height);
        app.Initialize();
        using var accessibility = LinuxAccessibility.TryCreate(app, options.Title);
        mappingStarted = true;
        X11.XMapWindow(display, window);
        X11.XFlush(display);

        long lastFrame = Stopwatch.GetTimestamp(), nextFrame = lastFrame;
        long foregroundTicks = IntervalTicks(FramePacing.GetInterval(true));
        long inactiveTicks = IntervalTicks(FramePacing.GetInterval(false));
        long eventPollTicks = IntervalTicks(TimeSpan.FromMilliseconds(16));
        bool wasActive = false, wasPresenting = false;
        while (!close && !app.ExitRequested)
        {
            ReadEvents(clipboard, touch);
            input.Text.FlushComposition();
            clipboard.Update();
            if (close) break;
            bool active = mapped && focused;
            bool presenting = mapped && (active || app.RunWhenInactive);
            app.SetActive(active);
            input.UpdateGamepads(presenting);

            // Pump tasks even when not presenting; a wake-up must not bypass the frame cap.
            ownerLoop.Pump();
            if (app.ExitRequested) break;
            long now = Stopwatch.GetTimestamp();
            if (active != wasActive || presenting != wasPresenting)
                nextFrame = lastFrame = now; // do not catch up from an inactive or unmapped interval
            wasActive = active;
            wasPresenting = presenting;
            long interval = active ? foregroundTicks : inactiveTicks;

            if (presenting && now >= nextFrame)
            {
                (int w, int h) = graphics.Size(nativeWidth, nativeHeight);
                if (w != width || h != height)
                {
                    (width, height) = (w, h);
                    graphics.SizeChanged();
                    app.Resize(w, h, options.Width, options.Height);
                }
                if (app.TickAfterPump(BclCompat.GetElapsedTime(lastFrame, now))) graphics.Present();
                if (app.IsDisposed) break;
                lastFrame = now;
                long finished = Stopwatch.GetTimestamp();
                long deadline = nextFrame + interval;
                // Follow absolute deadlines to avoid drift from variable CPU work.
                // Re-anchor after a missed slot instead of issuing a burst of catch-up frames.
                nextFrame = interval == 0 ? finished : finished >= deadline + interval ? finished + interval : deadline;
            }

            if (accessibility != null)
            {
                bool screenOrigin = X11.XTranslateCoordinates(display, window, root, 0, 0, out int screenX, out int screenY, out _) != 0;
                accessibility.Update(width, height, new Rect(screenX, screenY, nativeWidth, nativeHeight),
                    mapped, active, screenOrigin);
            }
            if (presenting && interval == 0) continue;
            long remaining = presenting ? nextFrame - Stopwatch.GetTimestamp() : inactiveTicks;
            long waitTicks = Math.Min(remaining, eventPollTicks);
            if (waitTicks > 0) wake.WaitOne(BclCompat.GetElapsedTime(0, waitTicks));
        }
    }

    private static long IntervalTicks(TimeSpan interval) =>
        interval == TimeSpan.Zero ? 0 : Math.Max(1, (long)Math.Round(interval.TotalSeconds * Stopwatch.Frequency));

    internal (GameStorage Storage, IRegistry Registry) CreateProfile()
    {
        string data = options.StorageDirectory;
        string cache = options.CacheRoot;
        if (string.IsNullOrWhiteSpace(data))
        {
            BclCompat.ThrowIfNullOrWhiteSpace(options.ApplicationId);
            if (options.ApplicationId is "." or ".." || options.ApplicationId.Any(c => !BclCompat.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.')))
                throw new ArgumentException("ApplicationId must be a simple name.", nameof(options));
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string Xdg(string variable, string fallback)
            {
                string candidate = Environment.GetEnvironmentVariable(variable);
                return !string.IsNullOrEmpty(candidate) && Path.IsPathFullyQualified(candidate) ? candidate : Path.Combine(home, fallback);
            }
            data = Path.Combine(Xdg("XDG_DATA_HOME", ".local/share"), options.ApplicationId);
            if (string.IsNullOrWhiteSpace(cache)) cache = Path.Combine(Xdg("XDG_CACHE_HOME", ".cache"), options.ApplicationId);
        }
        if (string.IsNullOrWhiteSpace(cache)) cache = data;
        GameStorage storage = GameStorage.FromRoots(data, cache, data);
        CopyLegacySettings(Path.Combine(data, "settings.json"), ((DirectoryUserData)storage.UserData).DirectoryPath);
        return (storage, new UserDataRegistry(storage.UserData));
    }

    private static void CopyLegacySettings(string source, string userDirectory)
    {
        string destination = Path.Combine(userDirectory, "settings.json");
        if (!File.Exists(source) || File.Exists(destination)) return;
        Directory.CreateDirectory(userDirectory);
        string temp = Path.Combine(userDirectory, ".settings-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.Copy(source, temp);
            File.Move(temp, destination);
        }
        catch (IOException) when (File.Exists(destination) || !File.Exists(source)) { }
        finally { File.Delete(temp); }
    }

    private void ReadEvents(X11Clipboard clipboard, X11Touch touch)
    {
        nint* ev = stackalloc nint[24];
        nint* peek = stackalloc nint[24];
        for (int processed = 0; processed < 512 && X11.XPending(display) != 0; processed++)
        {
            X11.XNextEvent(display, ev);
            if (clipboard.Handle(ev)) continue;
            if (touch?.Handle(ev, width / (float)Math.Max(1, nativeWidth), height / (float)Math.Max(1, nativeHeight)) == true) continue;
            int type = *(int*)ev;
            if (type is not (X11.KeyPress or X11.KeyRelease or X11.FocusIn or X11.FocusOut or X11.Unmap or X11.Destroy)
                && input.Text.Filter(ev)) continue;
            switch (type)
            {
                case X11.FocusIn: focused = true; input.Text.SetFocus(true); break;
                case X11.FocusOut: focused = false; input.Text.SetFocus(false); input.Reset(); break;
                case X11.Map: mapped = true; break;
                case X11.Unmap: mapped = false; focused = false; input.Text.SetFocus(false); input.Reset(); break;
                case X11.Destroy:
                    close = true;
                    monitors = null;
                    window = 0;
                    return;
                case X11.ClientMessage:
                    var client = (X11.ClientEvent*)ev;
                    if (client->Window == window && client->Message == wmProtocols && client->Format == 32 &&
                        unchecked((nuint)client->Data0) == wmDelete) { close = true; return; }
                    break;
                case X11.Configure:
                    var resized = (X11.ConfigureEvent*)ev;
                    if (resized->Window == window && resized->Width > 0 && resized->Height > 0)
                    {
                        (nativeWidth, nativeHeight) = (resized->Width, resized->Height);
                        monitors.Invalidate();
                    }
                    break;
                case X11.Mapping:
                    X11.XRefreshKeyboardMapping(ev);
                    break;
                case X11.KeyPress:
                case X11.KeyRelease:
                    var key = (X11.PointerEvent*)ev;
                    if (!detectableRepeat && type == X11.KeyRelease && X11.XPending(display) != 0)
                    {
                        X11.XPeekEvent(display, peek);
                        var next = (X11.PointerEvent*)peek;
                        if (next->Header.Type == X11.KeyPress && next->Window == key->Window &&
                            next->Detail == key->Detail && next->Time == key->Time) break;
                    }
                    input.QueueKey(*key);
                    break;
                case X11.ButtonPress:
                case X11.ButtonRelease:
                case X11.Motion:
                    var pointer = (X11.PointerEvent*)ev;
                    input.Pointer(pointer->X, pointer->Y, type == X11.Motion ? 0 : pointer->Detail, type == X11.ButtonPress);
                    break;
            }
        }
    }

    private bool HasAtom(nuint target, nuint property, nuint atom)
    {
        VerifyOwner();
        int result = X11.XGetWindowProperty(display, target, property, 0, 4096, 0, atomType,
            out nuint actualType, out int format, out nuint count, out _, out nint data);
        try
        {
            if (result != 0 || data == 0 || actualType != atomType || format != 32) return false;
            for (nuint i = 0; i < count; i++) if (((nuint*)data)[i] == atom) return true;
            return false;
        }
        finally { if (data != 0) X11.XFree(data); }
    }

    private void VerifyOwner() => (loop ?? throw new InvalidOperationException("LinuxHost is not running.")).VerifyAccess();
    public void InvokeOnRenderThread(Action action) => (loop ?? throw new InvalidOperationException("LinuxHost is not running.")).Invoke(action);
    public T InvokeOnRenderThread<T>(Func<T> action) => (loop ?? throw new InvalidOperationException("LinuxHost is not running.")).Invoke(action);

    /// <summary>Sets the X11 window icon using an encoded image.</summary>
    public void SetIcon(ReadOnlyMemory<byte> image, int width, int height)
    {
        VerifyOwner();
        if (wayland != null) wayland.SetIcon(image, width, height);
        else if (window != 0) appearance.SetIcon(image, width, height);
    }

    public void SetPreferredWindowSize(int width, int height)
    {
        VerifyOwner();
        BclCompat.ThrowIfNegativeOrZero(width);
        BclCompat.ThrowIfNegativeOrZero(height);
        // Wayland does not have an XResizeWindow equivalent; leave geometry to the compositor.
        if (wayland != null) return;
        X11.XResizeWindow(display, window, (uint)width, (uint)height);
        X11.XFlush(display);
    }
    /// <summary>Gets a snapshot of active outputs on the running host thread.</summary>
    public IReadOnlyList<LinuxDisplay> GetDisplays()
    {
        VerifyOwner();
        if (wayland != null) return wayland.GetDisplays();
        return display == 0 ? Array.Empty<LinuxDisplay>() : X11Displays.Enumerate(display, root, screen);
    }

    public void SetFullScreen(bool fullScreen)
    {
        VerifyOwner();
        if (wayland != null) { wayland.SetFullScreen(fullScreen); return; }
        if (!CanToggleFullScreen || window == 0) return;
        if (!mappingStarted)
        {
            // WMs read the initial _NET_WM_STATE at the first MapRequest.
            if (fullScreen)
            {
                nuint initial = netFullscreen;
                X11.XChangeProperty(display, window, netState, atomType, 32, 0, &initial, 1);
            }
            else X11.XDeleteProperty(display, window, netState);
            return;
        }
        nint* word = stackalloc nint[24];
        new Span<nint>(word, 24).Clear();
        *(X11.ClientEvent*)word = new()
        {
            Header = new() { Type = X11.ClientMessage, Display = display },
            Window = window, Message = netState, Format = 32, Data0 = fullScreen ? 1 : 0,
            Data1 = unchecked((nint)netFullscreen), Data3 = 1
        };
        X11.XSendEvent(display, root, 0, X11.FullscreenEventMask, word);
        X11.XFlush(display);
    }
    public void ToggleFullScreen() => SetFullScreen(!IsFullScreen);
}
