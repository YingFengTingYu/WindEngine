using WindEngine.Input;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.App.Services;
using WindEngine.Audio.Decoding;
using WindEngine.Platforms.Uwp.Audio;
using WindEngine.Graphics.Rendering;
using WindEngine;
using WindEngine.Platforms.Accessibility;
using System.Diagnostics;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.Core;
using Windows.Foundation;
using Windows.Graphics.Display;
using Windows.Storage;
using Windows.UI.Core;
using Windows.UI.ViewManagement;

namespace WindEngine.Platforms.Uwp
{
    public sealed partial class UwpHost : IFrameworkView, IGraphicsDriverHost
    {
        private CoreWindow window = null!;
        private ApplicationView view = null!;
        private DisplayInformation display = null!;
        private CoreApplicationView applicationView = null!;
        private UwpInput input = null!;
        private Application? runtime;
        private WindowsUiAutomation? accessibility;
        private AppLoop loop = null!;
        private UwpAudio? audio;
        private UwpGraphics? renderer;
        private bool visible;
        private bool focused;
        private bool suspended;
        private bool closed;
        private bool exiting;
        private bool sizeChanged = true;
        private bool checkSize = true;
        private RenderDisplayOrientation interfaceOrientation = RenderDisplayOrientation.LandscapeLeft;
        private readonly Func<AppHostServices, Application> createApp;
        private readonly UwpHostOptions options;
        private readonly UwpGraphicsDrivers drivers;
        private readonly MusicDecoderRegistry musicDecoders;
        private readonly GameStorage storage;
        private readonly SystemNotifications notifications = UwpNotifications.Create();
        public IRegistry Registry { get; }

        public UwpHost(Func<AppHostServices, Application> createApp, UwpHostOptions? options = null, UwpGraphicsDrivers? drivers = null, IRegistry? registry = null, MusicDecoderRegistry? musicDecoders = null)
        {
            this.createApp = createApp ?? throw new ArgumentNullException(nameof(createApp));
            this.options = options ?? new UwpHostOptions();
            this.drivers = drivers ?? UwpGraphicsDrivers.CreateDefault();
            this.musicDecoders = musicDecoders;
            var data = ApplicationData.Current;
            storage = GameStorage.FromRoots(data.LocalFolder.Path, data.LocalCacheFolder.Path, data.LocalCacheFolder.Path);
            Registry = registry ?? new UwpRegistry(data.LocalSettings);
        }

        public bool IsActive => visible && focused && !suspended;
        public bool SupportsThreads => true;
        public RenderDisplayOrientation CurrentOrientation => interfaceOrientation switch
        {
            RenderDisplayOrientation.Portrait => RenderDisplayOrientation.Portrait,
            RenderDisplayOrientation.PortraitDown => RenderDisplayOrientation.PortraitDown,
            RenderDisplayOrientation.LandscapeRight => RenderDisplayOrientation.LandscapeRight,
            _ => RenderDisplayOrientation.LandscapeLeft
        };
        public nint WindowHandle => 0;
        public bool IsRenderThread => loop.CheckAccess();
        public bool CanToggleFullScreen => true;
        public bool IsFullScreen => view.IsFullScreenMode;
        public int BackBufferWidth { get; private set; } = 1;
        public int BackBufferHeight { get; private set; } = 1;
        public int DisplayWidth => display.ScreenWidthInRawPixels > 0 ? (int)display.ScreenWidthInRawPixels : BackBufferWidth;
        public int DisplayHeight => display.ScreenHeightInRawPixels > 0 ? (int)display.ScreenHeightInRawPixels : BackBufferHeight;
        public double Scale => display.LogicalDpi / 96.0;

        public void Initialize(CoreApplicationView appView)
        {
            ObjectDisposedException.ThrowIf(uninitialized, this);
            if (loop != null) throw new InvalidOperationException("Host already initialized.");
            loop = new AppLoop(WakeLoop);
            applicationView = appView;
            appView.Activated += OnActivated;
            CoreApplication.Suspending += OnSuspending;
            CoreApplication.Resuming += OnResuming;
        }

        public void SetWindow(CoreWindow coreWindow)
        {
            window = coreWindow;
            view = ApplicationView.GetForCurrentView();
            display = DisplayInformation.GetForCurrentView();
            input = new UwpInput(window, () => Scale, options.EnableGravity ? display : null);
            visible = window.Visible;
            input.SetGravityActive(IsActive);
            window.Activated += OnWindowActivated;
            window.VisibilityChanged += OnVisibilityChanged;
            window.Closed += OnClosed;
            window.SizeChanged += OnSizeChanged;
            accessibility = new(UwpAccessibility.GetWindowHandle(window), getHostProvider: UwpAccessibility.GetHostProvider(window));
            window.AutomationProviderRequested += OnAutomationProviderRequested;
            display.DpiChanged += OnDisplayChanged;
            display.OrientationChanged += OnDisplayChanged;
        }

        public void Load(string entryPoint)
        {
        }

        public void Run()
        {
            while (!visible && !closed)
            {
                window.Dispatcher.ProcessEvents(CoreProcessEventsOption.ProcessOneAndAllPending);
            }

            if (closed)
            {
                return;
            }

            try
            {
                UpdateSize();
                renderer = drivers.Create(options.Backend, Registry, this, window);
                view.Title = options.Title;
                if (options.EnableAudio)
                {
                    audio = new UwpAudio();
                    Task.Run(audio.Start).GetAwaiter().GetResult();
                    audio.SetActive(visible && !suspended);
                }

                runtime = AppHostServices.Create(createApp, new(renderer.Driver, input, Registry, SetCursor)
                {
                    TextInput = input,
                    Audio = audio,
                    MusicDecoders = musicDecoders,
                    Loop = loop,
                    Presentation = PresentationHost.Desktop(new(0)),
                    OpenMicrophoneAsync = UwpMicrophone.OpenAsync,
                    SystemLanguageProvider = static () => global::Windows.System.UserProfile.GlobalizationPreferences.Languages.FirstOrDefault(),
                    Storage = storage,
                    Notifications = notifications,
                    Interaction = UwpInteraction.Create()
                });
                runtime.Resize(BackBufferWidth, BackBufferHeight, options.Width, options.Height);
                runtime.Initialize();
                accessibility?.Attach(runtime);
                RunFrames();
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, Uninitialize);
            }
        }

        private bool uninitialized;
        public void Uninitialize()
        {
            if (uninitialized)
            {
                return;
            }

            loop?.VerifyAccess();
            uninitialized = true;
            DisposalBatch cleanup = new();
            if (applicationView != null) cleanup.Run(() => applicationView.Activated -= OnActivated);
            cleanup.Run(() => CoreApplication.Suspending -= OnSuspending);
            cleanup.Run(() => CoreApplication.Resuming -= OnResuming);
            if (window != null)
            {
                cleanup.Run(() => window.Activated -= OnWindowActivated);
                cleanup.Run(() => window.VisibilityChanged -= OnVisibilityChanged);
                cleanup.Run(() => window.Closed -= OnClosed);
                cleanup.Run(() => window.SizeChanged -= OnSizeChanged);
                cleanup.Run(() => window.AutomationProviderRequested -= OnAutomationProviderRequested);
            }

            if (display != null)
            {
                cleanup.Run(() => display.DpiChanged -= OnDisplayChanged);
                cleanup.Run(() => display.OrientationChanged -= OnDisplayChanged);
            }

            cleanup.Dispose(accessibility);
            cleanup.Dispose(runtime);
            cleanup.Dispose(notifications);
            cleanup.Dispose(loop);
            cleanup.Dispose(input);
            cleanup.Dispose(renderer);
            cleanup.Dispose(audio);
            cleanup.ThrowIfFailed("UWP host cleanup failed.");
        }

        private void OnAutomationProviderRequested(CoreWindow sender, AutomationProviderRequestedEventArgs args)
        {
            if (accessibility != null)
            {
                args.AutomationProvider = accessibility.GetRoot(BackBufferWidth, BackBufferHeight, visible && !suspended, IsActive);
                // Keep CoreWindow from falling back to its default window provider.
                args.Handled = true;
            }
        }

        public void ExitGame()
        {
            exiting = true;
        }

        public void CompensateForSlowUpdate()
        {
        }

        public void InvokeOnRenderThread(Action action)
        {
            InvokeOnRenderThread(() =>
            {
                action();
                return true;
            });
        }

        public T InvokeOnRenderThread<T>(Func<T> action)
        {
            return loop.Invoke(action);
        }

        private void WakeLoop()
        {
            if (window == null || uninitialized)
            {
                return;
            }

            _ = window.Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
            {
                if (!uninitialized)
                {
                    loop.Pump();
                }
            });
        }

        private void SetCursor(CursorRequest request)
        {
            window.PointerCursor = new CoreCursor(request.Type switch
            {
                MouseCursorType.Link => CoreCursorType.Hand,
                MouseCursorType.Text => CoreCursorType.IBeam,
                _ => CoreCursorType.Arrow
            }, 0);
        }

        public void SetPreferredWindowSize(int width, int height)
        {
            if (!IsFullScreen && width > 0 && height > 0)
            {
                view.TryResizeView(new Size(width / Scale, height / Scale));
            }

            sizeChanged = true;
            checkSize = true;
        }

        public void SetFullScreen(bool fullScreen)
        {
            if (fullScreen && !IsFullScreen)
            {
                view.TryEnterFullScreenMode();
            }
            else if (!fullScreen && IsFullScreen)
            {
                view.ExitFullScreenMode();
            }

            checkSize = true;
            sizeChanged = true;
        }

        public void ToggleFullScreen() => SetFullScreen(!IsFullScreen);
        private void RunFrames()
        {
            long lastFrame = Stopwatch.GetTimestamp();
            while (!closed && !exiting && !runtime.ExitRequested)
            {
                loop.Pump();
                if (runtime.ExitRequested) break;
                if (!visible || suspended)
                {
                    window.Dispatcher.ProcessEvents(CoreProcessEventsOption.ProcessOneAndAllPending);
                    lastFrame = Stopwatch.GetTimestamp();
                    continue;
                }

                window.Dispatcher.ProcessEvents(CoreProcessEventsOption.ProcessAllIfPresent);
                if (closed || !visible || suspended)
                {
                    continue;
                }

                if (checkSize)
                {
                    UpdateSize();
                }

                if (sizeChanged)
                {
                    runtime.Resize(BackBufferWidth, BackBufferHeight, options.Width, options.Height);
                    sizeChanged = false;
                }

                long now = Stopwatch.GetTimestamp();
                double elapsed = Stopwatch.GetElapsedTime(lastFrame, now).TotalSeconds;
                if (runtime.Presentation.Enabled && !runtime.Presentation.Pending)
                {
                    double remaining = runtime.Presentation.NextInterval(TimeSpan.Zero).TotalSeconds - elapsed;
                    if (remaining > 0)
                    {
                        // Keep servicing CoreDispatcher and suspend notifications even at a 1 Hz cap.
                        Thread.Sleep(Math.Min(4, (int)(remaining * 1000)));
                        continue;
                    }
                }
                lastFrame = now;
                runtime.SetActive(IsActive);
                bool drawn = runtime.TickAfterPump(TimeSpan.FromSeconds(Math.Max(0, elapsed)));
                if (runtime.IsDisposed) break;
                accessibility?.Update(BackBufferWidth, BackBufferHeight, visible && !suspended, IsActive);
                if (drawn || (!runtime.Presentation.Enabled && !runtime.ExitRequested))
                {
                    long start = Stopwatch.GetTimestamp();
                    renderer.Present();
                    runtime.Presentation.Submitted(start);
                }
            }

            Registry.Flush();
        }

        private void UpdateSize()
        {
            checkSize = false;
            // CoreWindow supplies bounds and pointer coordinates in the current display orientation.
            RenderDisplayOrientation orientation = display.CurrentOrientation switch
            {
                DisplayOrientations.Portrait => RenderDisplayOrientation.Portrait,
                DisplayOrientations.PortraitFlipped => RenderDisplayOrientation.PortraitDown,
                DisplayOrientations.LandscapeFlipped => RenderDisplayOrientation.LandscapeRight,
                _ => RenderDisplayOrientation.LandscapeLeft
            };
            if (orientation != interfaceOrientation)
            {
                interfaceOrientation = orientation;
                input.Reset();
            }

            Windows.Foundation.Rect bounds = window.Bounds;
            int width = Math.Max(1, (int)Math.Round(bounds.Width * Scale));
            int height = Math.Max(1, (int)Math.Round(bounds.Height * Scale));
            if (width != BackBufferWidth || height != BackBufferHeight)
            {
                BackBufferWidth = width;
                BackBufferHeight = height;
                renderer?.Resize();
                sizeChanged = true;
            }
        }

        private void OnActivated(CoreApplicationView sender, IActivatedEventArgs args)
        {
            if (args is ToastNotificationActivatedEventArgs toast && toast.Argument.StartsWith(UwpNotifications.Prefix,StringComparison.Ordinal))
                notifications.ReceiveActivation(toast.Argument[UwpNotifications.Prefix.Length..]);
            window.Activate();
            visible = window.Visible;
        }

        private void OnClosed(CoreWindow sender, CoreWindowEventArgs args) => closed = true;
        private void OnSizeChanged(CoreWindow sender, WindowSizeChangedEventArgs args) => checkSize = true;
        private void OnDisplayChanged(DisplayInformation sender, object args) => checkSize = true;
        private void OnWindowActivated(CoreWindow sender, WindowActivatedEventArgs args)
        {
            focused = args.WindowActivationState != CoreWindowActivationState.Deactivated;
            ApplyActiveState();
        }

        private void OnVisibilityChanged(CoreWindow sender, VisibilityChangedEventArgs args)
        {
            visible = args.Visible;
            ApplyActiveState();
        }

        private void OnSuspending(object? sender, SuspendingEventArgs args)
        {
            suspended = true;
            ApplyActiveState();
            Registry.Flush();
        }

        private void OnResuming(object? sender, object args)
        {
            suspended = false;
            checkSize = true;
            ApplyActiveState();
        }

        private void ApplyActiveState()
        {
            input.SetGravityActive(IsActive);
            input.SetTextInputActive(IsActive);
            if (!IsActive)
            {
                input.Reset();
            }

            runtime?.SetActive(IsActive);
            runtime?.Presentation.ResetTiming(!visible || suspended || (!IsActive && !runtime.RunWhenInactive));
            audio?.SetActive(visible && !suspended);
        }
    }
}
