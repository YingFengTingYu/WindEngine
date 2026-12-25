using System.Diagnostics;
using System.Net.Http;
using System.Text;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Audio.Decoding;
using WindEngine.Audio.Devices;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Input;
using WindEngine.UI.Overlays;

namespace WindEngine.Platforms.Vita.Homebrew;

public sealed record VitaHostOptions
{
    public GraphicsBackend GraphicsBackend { get; init; } = GraphicsBackend.Auto;
    public int LogicalWidth { get; init; } = 960;
    public int LogicalHeight { get; init; } = 544;
    public string? StorageDirectory { get; init; }
    public int SaveBytes { get; init; } = 2 * 1024 * 1024;
    public bool EnableAudio { get; init; } = true;
    /// <summary>Observes each accepted block on the audio thread. Samples are interleaved stereo
    /// PCM16 at 48 kHz and are valid only during the callback. Do not block the audio thread.</summary>
    public Action<ReadOnlySpan<short>>? AudioSubmitted { get; init; }
    /// <summary>Enable local reminders while the application is running.</summary>
    public bool EnableNotifications { get; init; }
    /// <summary>Opt in to consuming the start/resume AppUtil event. Treat the argument as untrusted input.</summary>
    public Action<string>? LiveAreaActivated { get; init; }
    public bool EnableInlineKeyboard { get; init; }
    public bool EnableExternalHid { get; init; }
    public bool EnableGravity { get; init; }
    public bool EnableMotion { get; init; }
    public bool EnableTouchForce { get; init; }
    /// <summary>Optional render-thread observer after EndFrame, before display swap.</summary>
    public Action<IGraphicsDriver>? BeforePresent { get; init; }
    public bool EnableRearTouch { get; init; }
}

/// <summary>Single-window PS Vita host. Construct, run and dispose on the application thread.</summary>
public sealed unsafe class VitaHost : IGraphicsDriverHost, IDisposable
{
    private readonly AppLoop loop = new();
    private readonly AutoResetEvent wake = new(false);
    private readonly VitaInput input;
    private readonly VitaTextInput textInput = new();
    private readonly VitaGraphicsBackend backend;
    private readonly VitaAudio audio;
    private readonly VitaMessages messages;
    private readonly HttpClient http;
    private readonly bool appUtil, ownsNotificationModule;
    private long nextPowerTick;
    private bool active = true, disposed, started;
    private SoftwareCursor cursor;
    private VitaCamera camera;
    public Application Application { get; }
    public IGraphicsDriver Graphics => backend.Driver;
    public VitaHostOptions Options { get; }
    public VitaSaveSlots SaveSlots { get; }

    internal void VerifySaveAccess()
    {
        loop.VerifyAccess();
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!appUtil) throw new PlatformNotSupportedException("Vita AppUtil unavailable.");
    }
    public nint WindowHandle => 0;
    public int DisplayWidth => BackBufferWidth;
    public int DisplayHeight => BackBufferHeight;
    public int BackBufferWidth => 960;
    public int BackBufferHeight => 544;
    public bool IsFullScreen => true;
    public bool IsRenderThread => loop.CheckAccess();
    public IReadOnlyList<InputTouch> RearTouches => input.RearTouches;
    public VitaMotionSample? Motion => input.Motion;
    /// <summary>Current force in [0,1] for a contact on the selected panel, or null if unavailable.</summary>
    public float? GetTouchForce(int id, bool rear = false) => input.TouchForce(id, rear);
    /// <summary>Reset system idle timers while active. Turn off after the foreground activity finishes.</summary>
    public bool KeepAwake { get; set; }
    public VitaBatteryState GetBatteryState() => VitaSystem.Battery();
    /// <summary>Explicitly start one camera. Capture and dispose on the host thread.</summary>
    public VitaCamera OpenCamera(VitaCameraFacing facing)
    {
        loop.VerifyAccess();
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!active || camera is { IsClosed: false }) throw new InvalidOperationException("Camera unavailable.");
        return camera = new VitaCamera(loop, facing);
    }

    public bool CircleConfirms => Application.UI.Services.SwapConfirmAndBack;
    /// <summary>External controller slot 0–3. Returns null for the handheld or when unavailable.</summary>
    public VitaControllerBattery? GetControllerBattery(int slot) => input.Battery(slot);

    public VitaHost(Func<AppHostServices, Application> create, VitaHostOptions? options = null,
        IRegistry? registry = null, MusicDecoderRegistry? musicDecoders = null, VitaGraphicsDrivers? drivers = null)
    {
        ArgumentNullException.ThrowIfNull(create);
        Options = options ?? new();
        try
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Options.LogicalWidth);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Options.LogicalHeight);
            SceAppUtilInitParam init = default;
            SceAppUtilBootParam boot = default;
            appUtil = sceAppUtilInit(&init, &boot) >= 0;
            SaveSlots = new(this);
            string root = Options.StorageDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrEmpty(root)) root = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetTempPath()));
            if (string.IsNullOrEmpty(root)) throw new IOException("Missing Vita user directory");
            Directory.CreateDirectory(root);
            messages = new(root);
            var user = new FixedSizeUserData(Path.Combine(root, "userdata", "save.bin"), Options.SaveBytes);
            registry ??= new UserDataRegistry(user);
            http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
            var storage = new GameStorage(user, Path.Combine(root, "cache"), Path.Combine(root, "content"))
            {
                ContentHttpClient = http
            };
            loop.SetWakeCallback(() => wake.Set());
            input = new VitaInput(Options);
            textInput.EnableInline = Options.EnableInlineKeyboard;
            textInput.HasKeyboard = () => input.Hid?.KeyboardUsed == true;
            backend = (drivers ?? VitaGraphicsDrivers.CreateDefault()).Create(this, Options.GraphicsBackend);
            if (Options.EnableAudio) audio = new VitaAudio(Options.AudioSubmitted);
            Application = AppHostServices.Create(create, new(Graphics, input, registry,
                request => cursor?.Set(request))
            {
                TextInput = textInput,
                Audio = audio,
                MusicDecoders = musicDecoders,
                Loop = loop,
                Presentation = PresentationHost.FixedSync("GXM uses the SDK next-frame display queue."),
                Storage = storage,
                Notifications = Options.EnableNotifications ? VitaSystem.OpenNotifications(out ownsNotificationModule) : null,
                ResourceFilesWorkerSafe = true,
                OpenResourceFile = OpenAsset,
                SystemLanguageProvider = Language,
                OpenMicrophoneAsync = static () => Task.FromResult<IMicrophoneCapture>(new VitaMicrophone()),
                Interaction = new(
                    () => FolderFileDialogs.PickAsync(Application, Path.Combine(root, "imports")),
                    (name, source) => FolderFileDialogs.SaveAsync(Path.Combine(root, "exports"), name, source),
                    uri => Task.FromResult(loop.Invoke(() => OpenUri(uri))),
                    messages.Report)
            });
            RefreshConfirmButton();
            cursor = new SoftwareCursor(Application.Render);
            Application.Resize(BackBufferWidth, BackBufferHeight, Options.LogicalWidth, Options.LogicalHeight);
            Application.Cursor.Refresh();
            Application.Initialize();
        }
        catch (Exception e)
        {
            var error = DisposalBatch.Preserve(e, Dispose);
            if (ReferenceEquals(error, e)) throw;
            throw error;
        }
    }

    private static Stream OpenAsset(string path)
    {
        string relative = path.Replace('\\', '/');
        if (relative.StartsWith('/') || relative.Contains(':') || Array.IndexOf(relative.Split('/'), "..") >= 0)
            throw new IOException("Expected a package-relative asset name");
        return File.OpenRead("/app0:/" + relative);
    }

    private bool OpenUri(Uri uri)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme is not ("https" or "http")) return false;
        fixed (byte* text = Encoding.UTF8.GetBytes(uri.AbsoluteUri + "\0"))
            return sceAppMgrLaunchAppByUri(0, text) >= 0;
    }

    private string Language()
    {
        int language;
        if (!appUtil || sceAppUtilSystemParamGetInt((uint)SceSystemParamId.SCE_SYSTEM_PARAM_ID_LANG, &language) < 0)
            return "en-US";
        return language switch
        {
            0 => "ja", 1 => "en-US", 2 => "fr", 3 => "es", 4 => "de", 5 => "it", 6 => "nl",
            7 => "pt-PT", 8 => "ru", 9 => "ko", 10 => "zh-TW", 11 => "zh-CN", 12 => "fi",
            13 => "sv", 14 => "da", 15 => "nb", 16 => "pl", 17 => "pt-BR", 18 => "en-GB",
            19 => "tr", _ => "en-US"
        };
    }

    private void RefreshConfirmButton()
    {
        int value = -1;
        if (appUtil && sceAppUtilSystemParamGetInt((uint)SceSystemParamId.SCE_SYSTEM_PARAM_ID_ENTER_BUTTON, &value) >= 0)
            Application.UI.Services.SwapConfirmAndBack = value == (int)SceSystemParamEnterButtonAssign.SCE_SYSTEM_PARAM_ENTER_BUTTON_CIRCLE;
    }

    private void ReceiveActivation()
    {
        if (appUtil && Options.LiveAreaActivated is { } notify && VitaSystem.ReceiveLiveArea() is { } argument)
            notify(argument);
    }

    private void SetActive(bool value)
    {
        if (value == active) return;
        active = value;
        if (active) RefreshConfirmButton();
        else
        {
            textInput.CloseInline();
            camera?.Dispose();
        }
        if (audio != null) audio.Active = active;
        Application.SetActive(active);
        if (!active) input.SuppressUntilReleased();
        Application.Input.Reset();
        if (active) ReceiveActivation();
        else Application.Registry.Flush();
    }

    private bool Poll()
    {
        SceAppMgrSystemEvent ev = default;
        if (sceAppMgrReceiveSystemEvent(&ev) >= 0)
        {
            switch ((SceAppMgrSystemEventType)ev.systemEvent)
            {
                case SceAppMgrSystemEventType.SCE_APPMGR_SYSTEMEVENT_REQUEST_QUIT: return false;
                case SceAppMgrSystemEventType.SCE_APPMGR_SYSTEMEVENT_ON_RESUME:
                case SceAppMgrSystemEventType.SCE_APPMGR_SYSTEMEVENT_ON_ACTIVATE: SetActive(true); break;
                case SceAppMgrSystemEventType.SCE_APPMGR_SYSTEMEVENT_ON_DEACTIVATE: SetActive(false); break;
            }
        }
        if (!active || !KeepAwake) nextPowerTick = 0;
        else if (Environment.TickCount64 >= nextPowerTick)
        {
            int rc = sceKernelPowerTick(SceKernelPowerTickType.SCE_KERNEL_POWER_TICK_DEFAULT);
            if (rc < 0) Console.Error.WriteLine($"Power tick failed (0x{rc:x8})");
            nextPowerTick = Environment.TickCount64 + 10000;
        }
        input.Update(active && !textInput.InlineActive);
        return true;
    }

    public void Run()
    {
        loop.VerifyAccess();
        ObjectDisposedException.ThrowIf(disposed, this);
        if (started) throw new InvalidOperationException("Host already used.");
        started = true;
        ReceiveActivation();
        bool startDown = false;
        long last = Stopwatch.GetTimestamp();
        while (!disposed && !Application.ExitRequested)
        {
            bool wasActive = active;
            if (!Poll()) break;
            var pads = input.GetGamePads();
            bool start = (pads[0].Buttons & InputGamePadButtons.Start) != 0;
            bool reopen = start && !startDown && textInput.Enabled;
            startDown = start;
            long now = Stopwatch.GetTimestamp();
            bool drawn = Application.Tick(wasActive == active ? Stopwatch.GetElapsedTime(last, now) : TimeSpan.Zero);
            last = now;
            if (Application.IsDisposed) break;
            input.Hid?.Pump(textInput, OnKeyRepeat);
            if (drawn)
            {
                if (input.Hid?.MouseAvailable == true)
                {
                    var point = input.GetMouseState().Position;
                    cursor.Draw(Application.Viewport.Transform.PixelsToLogical(point.X, point.Y));
                }
                Options.BeforePresent?.Invoke(Graphics);
                long submitted = Stopwatch.GetTimestamp();
                backend.Present();
                Application.Presentation.Submitted(submitted);
            }
            else if (!active) Application.Registry.Flush();
            Application.Presentation.WaitForPoll(wake, now, drawn);
            audio?.CheckHealth();
            if (active && messages.Pending && !Application.ExitRequested)
            {
                bool running = true;
                textInput.CloseInline();
                messages.Pump(backend.PresentDialog, () => (running = Poll()) && active && !Application.ExitRequested);
                if (!running) break;
                input.SuppressUntilReleased();
                Application.Input.Reset();
                last = Stopwatch.GetTimestamp();
            }
            else if (active && textInput.Enabled && !Application.ExitRequested)
            {
                if (reopen) ((ISoftwareKeyboardHandler)textInput).RequestSoftwareKeyboard(false);
                bool running = true;
                if (textInput.Pump(backend.PresentDialog, () => (running = Poll()) && active))
                {
                    if (!running) break;
                    input.SuppressUntilReleased();
                    Application.Input.Reset();
                    last = Stopwatch.GetTimestamp();
                }
            }
        }
    }

    private void OnKeyRepeat(KeyCode key)
    {
        using var scope = loop.Enter();
        Application.UI.HandleKeyDown(key);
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
        textInput.StopTextInput();
        cleanup.Dispose(camera);
        cleanup.Dispose(messages);
        cleanup.Dispose(cursor);
        cleanup.Dispose(Application);
        if (ownsNotificationModule) VitaSystem.UnloadNotifications();
        cleanup.Dispose(http);
        cleanup.Dispose(loop);
        cleanup.Dispose(wake);
        cleanup.Dispose(audio);
        cleanup.Dispose(input);
        cleanup.Dispose(backend);
        if (appUtil) sceAppUtilShutdown();
        cleanup.ThrowIfFailed("Vita host cleanup failed");
    }
}
