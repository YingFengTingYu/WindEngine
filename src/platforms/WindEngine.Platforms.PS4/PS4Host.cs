using System.Diagnostics;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Audio.Decoding;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Gnm;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Platforms.PS4;

public sealed record PS4HostOptions
{
    public GraphicsBackend GraphicsBackend { get; init; } = GraphicsBackend.Auto;
    public int LogicalWidth { get; init; } = 1280;
    public int LogicalHeight { get; init; } = 720;
    public string StorageDirectory { get; init; } = "/data/WindEngine";
    public bool EnableAudio { get; init; } = true;
    /// <summary>Mix normally and silence the output just before submission.</summary>
    public bool MuteAudio { get; init; }
    /// <summary>Runs on the render thread after EndFrame and before the VideoOut flip.</summary>
    public Action<GnmGraphicsDriver> BeforePresent { get; init; }
}

/// <summary>Single-window OpenOrbis host. Construct, run and dispose on the application thread.</summary>
public sealed class PS4Host : IGraphicsDriverHost, IDisposable
{
    private readonly AppLoop loop = new();
    private readonly AutoResetEvent wake = new(false);
    private readonly PS4InputSource input;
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

    public PS4Host(Func<AppHostServices, Application> create, PS4HostOptions options = null,
        IRegistry registry = null, MusicDecoderRegistry musicDecoders = null)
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
            var user = new PS4UserData(root);
            registry ??= new UserDataRegistry(user);
            var storage = new GameStorage(user, Path.Combine(root, "cache"), Path.Combine(root, "content"));
            loop.SetWakeCallback(() => wake.Set());
            input = new PS4InputSource();
            Graphics = new GnmGraphicsDriver();
            if (Options.EnableAudio) audio = new PS4AudioDevice(Options.MuteAudio);
            Application = AppHostServices.Create(create, new(Graphics, input, registry,
                request => cursor?.Set(request), Audio: audio, MusicDecoders: musicDecoders, Loop: loop)
            {
                Storage = storage,
                OpenResourceFile = OpenAsset,
                ResourceFilesWorkerSafe = true,
                SystemLanguageProvider = PS4System.Language
            });
            Application.UI.Services.SwapConfirmAndBack = PS4System.CircleConfirms;
            cursor = new SoftwareCursor(Application.Render);
            Application.Resize(BackBufferWidth, BackBufferHeight, Options.LogicalWidth, Options.LogicalHeight);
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

    public void Run()
    {
        loop.VerifyAccess();
        ObjectDisposedException.ThrowIf(disposed, this);
        if (started) throw new InvalidOperationException("Host already used.");
        started = true;
        long previous = Stopwatch.GetTimestamp();
        while (!disposed && !Application.IsDisposed && !Application.ExitRequested)
        {
            bool active = PS4System.IsActive;
            if (active != Application.IsActive)
            {
                audio?.SetActive(active);
                Application.SetActive(active);
                Application.Input.Reset();
                if (active) Application.UI.Services.SwapConfirmAndBack = PS4System.CircleConfirms;
                else Application.Registry.Flush();
                previous = Stopwatch.GetTimestamp();
            }
            long now = Stopwatch.GetTimestamp();
            bool drawn = Application.Tick(Stopwatch.GetElapsedTime(previous, now));
            previous = now;
            if (Application.IsDisposed) break;
            if (drawn)
            {
                var point = input.GetMouseState().Position;
                if (point.X >= 0 && point.Y >= 0)
                    cursor.Draw(Application.Viewport.Transform.PixelsToLogical(point.X, point.Y));
                Options.BeforePresent?.Invoke(Graphics);
                Graphics.Present();
            }
            else if (wake.WaitOne(16)) loop.Pump();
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
        cleanup.Dispose(input);
        cleanup.Dispose(Graphics);
        cleanup.ThrowIfFailed("PS4 host cleanup failed.");
    }
}
