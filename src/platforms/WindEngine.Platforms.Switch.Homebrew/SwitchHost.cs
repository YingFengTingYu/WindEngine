using WindEngine.Platforms.Switch.Homebrew.Input;
using WindEngine.Input;
using WindEngine.Platforms.Switch.Homebrew.Storage;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Decoding;
using WindEngine.Platforms.Switch.Homebrew.Audio;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using System.Diagnostics;
using System.Text;
using WindEngine.UI.Overlays;

namespace WindEngine.Platforms.Switch.Homebrew
{
    public sealed class SwitchHost : IGraphicsDriverHost, IGraphicsBudgetSource, IDisposable
    {
        unsafe GraphicsBudgetEstimate IGraphicsBudgetSource.EstimateBudget(long trackedBytes)
        {
            // libnx reserves the application's heap up front. The kernel's used size
            // includes that reservation, so total minus used is not the free heap.
            ulong limit;
            return Libnx.Nx.svcGetInfo(&limit, Libnx.Nx.InfoType_TotalMemorySize, Libnx.Nx.CUR_PROCESS_HANDLE, 0) == 0
                ? GraphicsBudgetEstimate.FromSharedLimit((long)limit) : default;
        }

        private readonly SwitchInputSource input = new(SwitchNative.SetMotors, TimeProvider.System);
        private readonly SwitchTextInputHandler textInput = new(SwitchNative.ShowKeyboard);
        private readonly SwitchGraphicsBackend backend;
        private readonly SwitchAudioEngine audio;
        private readonly HttpClient contentHttpClient;
        private readonly AppLoop loop = new();
        private readonly Queue<Action> applets = new();
        private readonly AutoResetEvent loopWake = new(false);
        private SoftwareCursor cursor;
        private readonly SwitchAccountUserData accountSave;
        private bool disposed;
        private readonly SwitchSession session;
        public Application Application { get; private set; }
        public SwitchHostOptions Options { get; }
        public nint WindowHandle => 0;
        public int BackBufferWidth => Options.OutputWidth;
        public int BackBufferHeight => Options.OutputHeight;
        public int DisplayWidth => BackBufferWidth;
        public int DisplayHeight => BackBufferHeight;
        public bool IsFullScreen => true;
        public bool IsRenderThread => this.loop.CheckAccess();

        public SwitchHost(Func<AppHostServices, Application> createApp, SwitchHostOptions options, SwitchGraphicsDrivers? drivers = null, IRegistry? registry = null, MusicDecoderRegistry? musicDecoders = null)
        {
            ArgumentNullException.ThrowIfNull(createApp);
            Options = options ?? throw new ArgumentNullException(nameof(options));
            if ((options.OutputWidth, options.OutputHeight) is not ((1280, 720) or (1920, 1080)))
            {
                throw new ArgumentOutOfRangeException(nameof(options), $"{options.OutputWidth}x{options.OutputHeight}",
                    "Switch OutputWidth and OutputHeight must be 1280x720 or 1920x1080.");
            }
            if (options.LogicalWidth < 1 || options.LogicalHeight < 1 || string.IsNullOrWhiteSpace(options.StorageDirectory))
            {
                throw new ArgumentException("Logical dimensions and a game-specific storage directory are required.", nameof(options));
            }

            // libnx forwards stderr to the debug console. The Unix default listener requires syslog.
            if (Trace.Listeners["Default"] is DefaultTraceListener defaultListener)
            {
                Trace.Listeners.Remove(defaultListener);
                Trace.Listeners.Add(new TextWriterTraceListener(Console.Error, "Default"));
            }

            // The runtime PAL maps POSIX absolute paths onto the SD card.
            string storageDirectory = options.StorageDirectory.StartsWith("sdmc:/", StringComparison.Ordinal)
                ? options.StorageDirectory[5..] : options.StorageDirectory;
            try
            {
                session = new SwitchSession();
                Directory.CreateDirectory(storageDirectory);
                GameUserData user = options.SaveMode switch
                {
                    SwitchSaveMode.Account => accountSave = new SwitchAccountUserData(),
                    SwitchSaveMode.DevelopmentSd => new FixedSizeUserData(Path.Combine(storageDirectory, "userdata", "save.bin"), options.DevelopmentSaveBytes),
                    _ => throw new ArgumentOutOfRangeException(nameof(options.SaveMode))
                };
                this.contentHttpClient = SwitchHttp.CreateClient();
                var storage = new GameStorage(user, Path.Combine(storageDirectory, "cache"), Path.Combine(storageDirectory, "content"))
                {
                    ContentHttpClient = this.contentHttpClient
                };
                registry ??= new UserDataRegistry(user);
                this.loop.SetWakeCallback(() => this.loopWake.Set());
                this.backend = (drivers ?? SwitchGraphicsDrivers.CreateDefault()).Create(this, options.GraphicsBackend, registry);
                if (options.EnableAudio)
                {
                    this.audio = SwitchAudioEngine.TryCreate();
                }

                this.input.SetTouchDisplaySize(BackBufferWidth, BackBufferHeight);
                this.textInput.ShouldOpenOnFocus = () => !this.input.HardwareKeyboardUsed && !this.input.HasTouchContacts;
                this.input.HardwareTextInput += this.textInput.ReceiveHardwareText;
                this.input.HardwareKeyRepeat += OnKeyRepeat;
                Application = AppHostServices.Create(createApp, new(this.backend.Driver, this.input, registry, SetCursor)
                {
                    TextInput = this.textInput,
                    Audio = this.audio,
                    MusicDecoders = musicDecoders,
                    Loop = this.loop,
                    Presentation = new PresentationHost
                    {
                        InitialRate = RenderRate.FollowDisplay,
                        Configure = this.backend.ConfigurePresentation,
                        Default = PresentationSupport.System("Switch swapchain timing is managed by the renderer.")
                    },
                    OpenMicrophoneAsync = static () => Task.FromResult<IMicrophoneCapture>(new SwitchMicrophone()),
                    SystemLanguageProvider = SwitchNative.GetSystemLanguage,
                    Storage = storage,
                    Interaction = new(
                        () => FolderFileDialogs.PickAsync(Application, Path.Combine(storageDirectory, "imports")),
                        (name, source) => FolderFileDialogs.SaveAsync(Path.Combine(storageDirectory, "exports"), name, source),
                        url => ScheduleApplet(() => SwitchNative.OpenUrl(url.AbsoluteUri) == 0),
                        (title, error) => ScheduleApplet(() =>
                        {
                            string details = error.ToString();
                            Console.Error.WriteLine($"{title}: {details}");
                            uint result = SwitchNative.ShowError(AppletText(title + "\n" + error.Message), AppletText(details));
                            if (result != 0) throw new IOException($"Switch error applet failed (0x{result:X}).", error);
                            return true;
                        })),
                    ResourceFilesWorkerSafe = true,
                    OpenResourceFile = static path => File.OpenRead("/romfs/" + Path.GetFileName(path))
                });
                this.cursor = new SoftwareCursor(Application.Render);
                Application.Resize(BackBufferWidth, BackBufferHeight, options.LogicalWidth, options.LogicalHeight);
                Application.Cursor.Refresh();
                Application.Initialize();
            }
            catch (Exception error)
            {
                Exception failure = DisposalBatch.Preserve(error, Dispose);
                if (ReferenceEquals(failure, error)) throw;
                throw failure;
            }
        }

        private bool started;
        public void Run()
        {
            AssertRenderThread();
            ObjectDisposedException.ThrowIf(disposed, this);
            if (started) throw new InvalidOperationException("Host already used.");
            started = true;
            Stopwatch timer = Stopwatch.StartNew();
            double previous = timer.Elapsed.TotalSeconds;
            bool plusWasPressed = false;
            while (!this.disposed && !Application.ExitRequested && SwitchNative.Poll(out SwitchNative.InputSnapshot snapshot, out int active) != 0)
            {
                bool focused = active != 0;
                this.input.Update(snapshot, focused);
                for (int slot = 1; slot < InputGamePadFrame.Capacity; slot++)
                {
                    SwitchNative.PollAdditional(out SwitchNative.InputSnapshot pad, active, slot);
                    this.input.UpdateAdditional(slot, pad, focused);
                }
                Application.SetActive(focused);
                this.audio?.SetActive(focused);
                long sample = Stopwatch.GetTimestamp();
                double current = timer.Elapsed.TotalSeconds;
                if (Options.EnableGravity) this.input.UpdateGravity(SwitchNative.ReadGravity(focused), current);
                bool drawn = Application.Tick(TimeSpan.FromSeconds(Math.Max(0, current - previous)));
                if (Application.IsDisposed) break;
                previous = current;
                this.input.PumpHardwareText();
                bool plusPressed = (this.input.GetGamePads()[0].Buttons & InputGamePadButtons.Start) != 0;
                bool reopenKeyboard = plusPressed && !plusWasPressed;
                plusWasPressed = plusPressed;
                if (drawn)
                {
                    if (this.input.MouseAvailable)
                    {
                        var pixel = this.input.GetMouseState().Position;
                        this.cursor.Draw(Application.Viewport.Transform.PixelsToLogical(pixel.X, pixel.Y));
                    }

                    long submitted = Stopwatch.GetTimestamp();
                    this.backend.Present();
                    Application.Presentation.Submitted(submitted);
                }
                else if (!focused) Application.Registry.Flush();
                Application.Presentation.WaitForPoll(this.loopWake, sample, drawn);

                if (focused && !Application.ExitRequested && applets.TryDequeue(out Action applet))
                {
                    // libnx applets suspend the game window. Enter after presenting and
                    // discard the input used to close the applet before the next frame.
                    Application.SetActive(false);
                    this.audio?.SetActive(false);
                    applet();
                    ResetAppletInput();
                    previous = timer.Elapsed.TotalSeconds;
                    continue;
                }

                if (focused && !Application.ExitRequested && !this.input.IsInputSuppressed && this.textInput.Pump(reopenKeyboard, value =>
                {
                    Application.SetActive(value);
                    this.audio?.SetActive(value);
                }))
                {
                    ResetAppletInput();
                    previous = timer.Elapsed.TotalSeconds;
                }

                this.audio?.CheckHealth();
            }
        }

        private Task<T> ScheduleApplet<T>(Func<T> action)
        {
            this.loop.VerifyAccess();
            this.loop.Lifetime.ThrowIfCancellationRequested();
            var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            applets.Enqueue(() =>
            {
                try { result.TrySetResult(action()); }
                catch (Exception error) { result.TrySetException(error); }
            });
            return result.Task.WaitAsync(this.loop.Lifetime);
        }

        private void ResetAppletInput()
        {
            SwitchNative.ResetInput();
            if (Options.EnableGravity) this.input.UpdateGravity(null, 0);
            this.input.SuppressUntilReleased();
            Application.Input.Reset();
        }

        private static string AppletText(string text)
        {
            const int limit = 1700;
            if (Encoding.UTF8.GetByteCount(text) <= limit) return text;
            int bytes = 0, characters = 0;
            foreach (Rune rune in text.EnumerateRunes())
            {
                bytes += rune.Utf8SequenceLength;
                if (bytes > limit) break;
                characters += rune.Utf16SequenceLength;
            }
            return text[..characters];
        }

        private void OnKeyRepeat(KeyCode key)
        {
            using AppLoop.Scope scope = this.loop.Enter();
            Application.UI.HandleKeyDown(key);
        }
        private void SetCursor(CursorRequest request) => this.cursor?.Set(request);
        private void AssertRenderThread()
        {
            if (!IsRenderThread)
            {
                throw new InvalidOperationException("Switch rendering must run on the host thread.");
            }
        }

        public void InvokeOnRenderThread(Action action) => this.loop.Invoke(action);

        public T InvokeOnRenderThread<T>(Func<T> action) => this.loop.Invoke(action);

        public void SetPreferredWindowSize(int width, int height)
        {
        }

        public void SetFullScreen(bool fullScreen)
        {
        }

        public void ToggleFullScreen()
        {
        }

        public void Dispose()
        {
            loop.VerifyAccess();
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            DisposalBatch cleanup = new();
            this.input.HardwareTextInput -= this.textInput.ReceiveHardwareText;
            this.input.HardwareKeyRepeat -= OnKeyRepeat;
            cleanup.Run(() => this.textInput.StopTextInput());
            cleanup.Run(() => this.cursor?.Dispose());
            this.cursor = null;
            cleanup.Run(() => Application?.Dispose());
            cleanup.Dispose(this.contentHttpClient);
            applets.Clear();
            cleanup.Dispose(this.loop);
            cleanup.Dispose(this.loopWake);
            cleanup.Run(() => this.audio?.Dispose());
            cleanup.Run(() => this.backend?.Dispose());
            cleanup.Dispose(this.accountSave);
            cleanup.Dispose(session);
            cleanup.ThrowIfFailed("Platform host cleanup failed.");
        }
    }
}
