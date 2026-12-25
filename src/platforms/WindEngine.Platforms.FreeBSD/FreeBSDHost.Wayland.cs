using WindEngine.Platforms.FreeBSD.Notifications;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Platforms.FreeBSD.Audio;
using System.Diagnostics;
using System.Globalization;

namespace WindEngine.Platforms.FreeBSD;

public sealed partial class FreeBSDHost
{
    private WaylandWindow wayland;

    private void RunWayland(Func<AppHostServices, Application> createApp)
    {
        using var nativeInput = new WaylandInput();
        using var window = new WaylandWindow(options, nativeInput);
        wayland = window;
        WindEngine.App.DesktopAppIcon.Apply(window.SetIcon);
        if (window.CloseRequested) return;
        (width, height) = (window.PixelWidth, window.PixelHeight);
        using var wake = new AutoResetEvent(false);
        using var ownerLoop = new AppLoop(() => wake.Set());
        loop = ownerLoop;
        window.ApplyBufferScale();
        var (storage, registry) = CreateProfile();
        using var graphics = FreeBSDGraphicsSelection.Create(options.Backend, registry.GetString("graphics.backend"),
            backend => WaylandGraphicsSession.Create(this, window, options with { Backend = backend }), out var selected);
        ActiveGraphicsBackend = selected;
        using var audio = options.EnableAudio ? OssPlayback.TryCreate() : null;
        using var notifications = FreeBSDNotifications.TryCreate(options.Title, window.RequestActivation);
        using var app = AppHostServices.Create(createApp, new AppHostServices(graphics.Driver, nativeInput,
            registry, window.SetCursor)
        {
            TextInput = nativeInput,
            Audio = audio,
            MusicDecoders = options.MusicDecoders,
            Loop = ownerLoop,
            Presentation = PresentationHost.Desktop(FramePacing, graphics.Configure),
            Storage = storage,
            Notifications = notifications?.Notifications,
            OpenMicrophoneAsync = options.EnableMicrophone && OssMicrophone.IsAvailable()
                ? () => OssMicrophone.OpenAsync() : null,
            SystemLanguageProvider = static () => CultureInfo.CurrentUICulture.Name,
            Speech = new(static () => SpeechDispatcherAccessibility.IsSupported,
                static _ => SpeechDispatcherAccessibility.GetVoicesAsync(), SpeechDispatcherAccessibility.CreateOutput),
            Interaction = FreeBSDDesktopInteraction.Create(ownerLoop, parentProvider: () => window.PortalParent),
            ResourceFilesWorkerSafe = true
        });
        app.Resize(width, height, options.Width, options.Height);
        app.Initialize();
        using var accessibility = FreeBSDAccessibility.TryCreate(app, options.Title);

        long lastFrame = Stopwatch.GetTimestamp(), nextFrame = lastFrame;
        long foregroundTicks = IntervalTicks(FramePacing.GetInterval(true));
        long inactiveTicks = IntervalTicks(FramePacing.GetInterval(false));
        long eventPollTicks = IntervalTicks(TimeSpan.FromMilliseconds(8));
        bool firstFrame = true, wasActive = false, wasPresenting = false;
        while (!app.ExitRequested)
        {
            window.Pump(0);
            if (window.CloseRequested) break;
            // Toplevel activation is used for pacing only; keyboard and pointer focus
            // must independently follow wl_seat events when those devices are bound.
            bool active = window.Activated;
            bool resized = width != window.PixelWidth || height != window.PixelHeight || window.NeedsBufferScale;
            bool presenting = firstFrame || resized || active || app.RunWhenInactive;
            app.SetActive(active);
            nativeInput.UpdateGamepads(active);
            notifications?.Pump();
            ownerLoop.Pump();
            if (app.ExitRequested) break;
            long now = Stopwatch.GetTimestamp();
            if (active != wasActive || presenting != wasPresenting)
                nextFrame = lastFrame = now;
            wasActive = active;
            wasPresenting = presenting;
            long interval = active ? foregroundTicks : inactiveTicks;
            if (presenting && (now >= nextFrame || app.Presentation.Pending))
            {
                if (resized)
                {
                    (width, height) = (window.PixelWidth, window.PixelHeight);
                    window.ApplyBufferScale();
                    graphics.Resize(width, height);
                    app.Resize(width, height, options.Width, options.Height);
                }
                bool draw = active || app.RunWhenInactive;
                if (draw) draw = app.TickAfterPump(BclCompat.GetElapsedTime(lastFrame, now));
                if (app.IsDisposed) break;
                if (draw || firstFrame || resized)
                {
                    long start = Stopwatch.GetTimestamp();
                    graphics.Present(draw);
                    app.Presentation.Submitted(start);
                }
                firstFrame = false;
                lastFrame = now;
                long finished = Stopwatch.GetTimestamp(), deadline = nextFrame + interval;
                if (app.Presentation.Enabled)
                {
                    interval = IntervalTicks(app.Presentation.NextInterval(TimeSpan.Zero));
                    nextFrame = now + interval;
                }
                else nextFrame = interval == 0 ? finished : finished >= deadline + interval ? finished + interval : deadline;
            }
            // Wayland does not expose a reliable screen-global window position.
            accessibility?.Update(width, height, new Rect(0, 0, window.Width, window.Height),
                !firstFrame, active, hasScreenOrigin: false);
            if (presenting && interval == 0) continue;
            long remaining = presenting ? nextFrame - Stopwatch.GetTimestamp() : inactiveTicks;
            long waitTicks = Math.Min(remaining, eventPollTicks);
            if (waitTicks > 0) wake.WaitOne(BclCompat.GetElapsedTime(0, waitTicks));
        }
    }
}
