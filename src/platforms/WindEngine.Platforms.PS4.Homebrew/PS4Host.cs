using System.Diagnostics;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Audio.Decoding;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Gnm;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Platforms.PS4.Homebrew;

public sealed record PS4HostOptions
{
    public GraphicsBackend GraphicsBackend { get; init; } = GraphicsBackend.Auto;
    public int LogicalWidth { get; init; } = 1280;
    public int LogicalHeight { get; init; } = 720;
    /// <summary>Use 1280 × 720 or 1920 × 1080 for the VideoOut buffers.</summary>
    public int OutputWidth { get; init; } = 1280;
    public int OutputHeight { get; init; } = 720;
    public string StorageDirectory { get; init; } = "/data/WindEngine";
    /// <summary>Opt in to the initial user's SceSaveData slot for user data and settings.
    /// Null preserves existing StorageDirectory saves. Cache and content stay outside the slot.</summary>
    public string? SaveDataSlot { get; init; }
    /// <summary>Size in 32 KiB blocks when creating a new slot. Existing slots retain their size.</summary>
    public int SaveDataBlocks { get; init; } = 96;
    /// <summary>Route controller touchpad contacts to the application's touch input.
    /// The touchpad click remains the Back button independently.</summary>
    public bool MapTouchpadToScreen { get; init; }
    /// <summary>Read HID key snapshots and US-layout text. Requires native keyboard mode in shadPS4.</summary>
    public bool EnableKeyboard { get; init; }
    /// <summary>Open the system editor for controller text entry. Secure fields require a physical keyboard.</summary>
    public bool EnableSoftwareKeyboard { get; init; }
    /// <summary>Read a merged relative mouse. Requires native mouse mode in shadPS4.</summary>
    public bool EnableMouse { get; init; }
    public bool EnableAudio { get; init; } = true;
    /// <summary>Mix normally and silence the output just before submission.</summary>
    public bool MuteAudio { get; init; }
    /// <summary>Opt in to consuming the process-wide SceSystemService queue on the application thread.
    /// Leave null when another event reader owns the queue.</summary>
    public PS4SystemEventHandler? SystemEvent { get; init; }
    /// <summary>Runs on the render thread after EndFrame and before the VideoOut flip.</summary>
    public Action<GnmGraphicsDriver>? BeforePresent { get; init; }
}

/// <summary>Single-window OpenOrbis host. Construct, run and dispose on the application thread.</summary>
public sealed class PS4Host : IGraphicsDriverHost, IDisposable
{
    private readonly AppLoop loop = new();
    private readonly AutoResetEvent wake = new(false);
    private readonly PS4InputSource input;
    private readonly PS4SaveData saveData;
    private readonly PS4AudioDevice audio;
    private readonly SoftwareCursor cursor;
    private bool started, disposed;

    public PS4HostOptions Options { get; }
    public Application Application { get; }
    public GnmGraphicsDriver Graphics { get; }
    public nint WindowHandle => 0;
    public int BackBufferWidth => Graphics.BackBufferWidth;
    public int BackBufferHeight => Graphics.BackBufferHeight;
    public int DisplayWidth => Graphics.DisplayWidth;
    public int DisplayHeight => Graphics.DisplayHeight;
    public bool IsFullScreen => true;
    public bool IsRenderThread => loop.CheckAccess();
    public long AudioFramesSubmitted => audio?.SubmittedFrames ?? 0;
    public long NonSilentAudioFrames => audio?.NonSilentFrames ?? 0;

    public PS4Host(Func<AppHostServices, Application> create, PS4HostOptions? options = null,
        IRegistry? registry = null, MusicDecoderRegistry? musicDecoders = null)
    {
        Options = options ?? new();
        try
        {
            ArgumentNullException.ThrowIfNull(create);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Options.LogicalWidth);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Options.LogicalHeight);
            if (Options.GraphicsBackend is not (GraphicsBackend.Auto or GraphicsBackend.Gnm))
                throw new NotSupportedException($"PS4 requires the GNM backend, requested {Options.GraphicsBackend}.");
            ArgumentException.ThrowIfNullOrWhiteSpace(Options.StorageDirectory);
            if (!Path.IsPathFullyQualified(Options.StorageDirectory))
                throw new ArgumentException("PS4 storage requires an absolute guest path.", nameof(options));

            string root = Path.GetFullPath(Options.StorageDirectory);
            Directory.CreateDirectory(root);
            input = new PS4InputSource(Options);
            if (Options.SaveDataSlot != null)
                saveData = new PS4SaveData(Options.SaveDataSlot, Options.SaveDataBlocks);
            GameUserData user = saveData is null ? new PS4UserData(root) : saveData;
            registry ??= new UserDataRegistry(user);
            var storage = new GameStorage(user, Path.Combine(root, "cache"), Path.Combine(root, "content"));
            loop.SetWakeCallback(() => wake.Set());
            Graphics = new GnmGraphicsDriver(Options.OutputWidth, Options.OutputHeight);
            if (Options.EnableAudio) audio = new PS4AudioDevice(Options.MuteAudio);
            Application = AppHostServices.Create(create, new(Graphics, input, registry,
                request => cursor?.Set(request))
            {
                TextInput = input.TextInput,
                Audio = audio,
                MusicDecoders = musicDecoders,
                Loop = loop,
                Presentation = PresentationHost.FixedSync("GNM submits a VSYNC flip to VideoOut."),
                Storage = storage,
                OpenResourceFile = OpenAsset,
                ResourceFilesWorkerSafe = true,
                SystemLanguageProvider = PS4System.Language
            });
            Application.UI.Services.SwapConfirmAndBack = PS4System.CircleConfirms;
            cursor = new SoftwareCursor(Application.Render);
            Application.Resize(BackBufferWidth, BackBufferHeight, Options.LogicalWidth, Options.LogicalHeight,
                PS4System.SafeArea(BackBufferWidth, BackBufferHeight));
            Application.Cursor.Refresh();
            Application.Initialize();
        }
        catch (Exception failure)
        {
            var error = DisposalBatch.Preserve(failure, Dispose);
            if (ReferenceEquals(error, failure)) throw;
            throw error;
        }
    }

    private static Stream OpenAsset(string path)
    {
        string relative = path.Replace('\\', '/');
        if (relative.StartsWith('/') || relative.Contains(':') || relative.Split('/').Contains(".."))
            throw new IOException("Expected a package-relative asset name.");
        return File.OpenRead("/app0/" + relative);
    }

    internal void ApplyActivity(bool active)
    {
        loop.VerifyAccess();
        if (active == Application.IsActive) return;
        audio?.SetActive(active);
        if (!active) input.SuppressUntilReleased();
        // Application.SetActive already resets the input dispatcher and its gesture history.
        Application.SetActive(active);
        if (Application.IsDisposed) return;
        if (active) RefreshDisplaySettings();
        else if (!Application.Registry.Flush()) throw new IOException("Could not flush settings on suspend.");
    }

    private void RefreshDisplaySettings()
    {
        Application.UI.Services.SwapConfirmAndBack = PS4System.CircleConfirms;
        Application.SetSafeAreaInsets(PS4System.SafeArea(BackBufferWidth, BackBufferHeight));
    }

    private void ReceiveEvent(int type, ReadOnlySpan<byte> parameters)
    {
        using var scope = loop.Enter();
        if (type is PS4System.OnResume or PS4System.DisplaySafeAreaUpdate) RefreshDisplaySettings();
        if (!disposed && !Application.IsDisposed) Options.SystemEvent(type, parameters);
    }

    private void RepeatKey(WindEngine.Input.KeyCode key) => Application.UI.HandleKeyDown(key);

    public void Run()
    {
        loop.VerifyAccess();
        ObjectDisposedException.ThrowIf(disposed, this);
        if (started) throw new InvalidOperationException("Host already used.");
        started = true;
        PS4SystemEventHandler receive = Options.SystemEvent != null ? ReceiveEvent : null;
        long previous = Stopwatch.GetTimestamp();
        while (!disposed && !Application.IsDisposed && !Application.ExitRequested)
        {
            bool active = PS4System.Poll(out int events);
            if (receive != null)
            {
                for (int i = 0; i < Math.Min(events, 16); ++i)
                    if (!PS4System.TryReceive(receive) || disposed || Application.IsDisposed || Application.ExitRequested) break;
                if (disposed || Application.IsDisposed || Application.ExitRequested) break;
            }
            if (active != Application.IsActive)
            {
                ApplyActivity(active);
                if (disposed || Application.IsDisposed || Application.ExitRequested) break;
                previous = Stopwatch.GetTimestamp();
            }
            if (active) input.Update();
            long now = Stopwatch.GetTimestamp();
            bool drawn = Application.Tick(Stopwatch.GetElapsedTime(previous, now));
            previous = now;
            if (Application.IsDisposed) break;
            if (active && !Application.ExitRequested && input.TextInput is { Enabled: true } keys)
            {
                using var scope = loop.Enter();
                bool editing = keys.Editing;
                keys.PumpText(RepeatKey);
                if (editing != keys.Editing && !disposed) input.SuppressUntilReleased();
            }
            if (disposed || Application.IsDisposed) break;
            if (drawn)
            {
                var point = input.GetMouseState().Position;
                if (point.X >= 0 && point.Y >= 0)
                    cursor.Draw(Application.Viewport.Transform.PixelsToLogical(point.X, point.Y));
                Options.BeforePresent?.Invoke(Graphics);
                long submitted = Stopwatch.GetTimestamp();
                Graphics.Present();
                Application.Presentation.Submitted(submitted);
            }
            Application.Presentation.WaitForPoll(wake, now, drawn);
            audio?.CheckHealth();
        }
    }

    public void InvokeOnRenderThread(Action action) => loop.Invoke(action);
    public T InvokeOnRenderThread<T>(Func<T> action) => loop.Invoke(action);
    public void SetPreferredWindowSize(int width, int height) => Graphics.SetPreferredBackBufferSize(width, height);
    public void SetFullScreen(bool fullScreen) => Graphics.SetFullScreen(fullScreen);
    public void ToggleFullScreen() => Graphics.ToggleFullScreen();

    public void Dispose()
    {
        if (disposed) return;
        loop.VerifyAccess();
        disposed = true;
        DisposalBatch cleanup = new();
        cleanup.Dispose(cursor);
        cleanup.Dispose(Application);
        cleanup.Dispose(loop);
        cleanup.Dispose(wake);
        cleanup.Dispose(audio);
        cleanup.Dispose(saveData);
        cleanup.Dispose(input);
        cleanup.Dispose(Graphics);
        cleanup.ThrowIfFailed("PS4 host cleanup failed.");
    }
}
