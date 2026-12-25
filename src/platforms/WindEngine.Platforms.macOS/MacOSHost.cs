using WindEngine.Platforms.macOS.Input;
using WindEngine.Input;
using WindEngine.Platforms.macOS.Platform;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Audio.Decoding;
using WindEngine.Platforms.macOS.Audio;
using WindEngine.Graphics.Metal;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.macOS
{
    using AppKit;
    using AVFoundation;
    using CoreGraphics;
    using Foundation;
    using WindEngine;
    using WindEngine.UI.Geometry;
    using System.Diagnostics;

    public sealed class MacOSHost : IMetalGraphicsHost, IGraphicsDriverHost, IGraphicsBudgetSource, IDisposable
    {
        GraphicsBudgetEstimate IGraphicsBudgetSource.EstimateBudget(long trackedBytes)
            => GraphicsBudgetEstimate.FromSystemMemory((long)NSProcessInfo.ProcessInfo.PhysicalMemory);

        internal int PresentationFramesPerSecond => options.MaxFramesPerSecond;
        internal TimeSpan PresentationFrameInterval => TimeSpan.FromSeconds(1.0 / PresentationFramesPerSecond);

        private readonly NSWindow window;
        private readonly MacOSInputSource inputSource;
        private readonly AppleAudioEngine audio;
        private readonly MacOSHostOptions options;
        public IRegistry Registry { get; }
        public MacOSTextInputHandler TextInputHandler { get; } = new();
        public Application Application => runtime;

        private readonly Stopwatch stopwatch = new();
        private readonly IMacOSGraphicsBackend graphicsBackend;
        private readonly Application runtime;
        private MacAccessibility? accessibility;
        private readonly AppLoop loop = new();
        private NSObject? audioEngineConfigurationObserver;
        private NSObject? screenParametersObserver;
        private NSObject? windowScreenObserver;
        private bool customFullScreen;
        private CGRect windowedFrame;
        private NSWindowStyle windowedStyle;
        private NSApplicationPresentationOptions? previousPresentationOptions;
        private bool audioRouteChangePending;
        private bool disposed;
        private bool initialized;
        private bool clientBoundsChanged = true;
        private int drawableWidth = 1;
        private int drawableHeight = 1;
        private double lastFrameSeconds;
        public MacOSHost(NSWindow window, MacOSInputSource inputSource, Func<AppHostServices, Application> createApp, MacOSHostOptions? options = null, MacOSGraphicsDrivers? drivers = null, IRegistry? registry = null, MusicDecoderRegistry? musicDecoders = null)
        {
            this.window = window ?? throw new ArgumentNullException(nameof(window));
            this.inputSource = inputSource ?? throw new ArgumentNullException(nameof(inputSource));
            this.options = options ?? new MacOSHostOptions();
            if (this.options.MaxFramesPerSecond is < 1 or > 1000)
            {
                throw new ArgumentOutOfRangeException(nameof(options));
            }

            var storage = AppleGameStorage.Create();
            Registry = registry ?? new AppleRegistry();
            loop.SetWakeCallback(WakeLoop);
            try
            {
                if (this.options.EnableAudio)
                {
                    audio = new AppleAudioEngine();
                }

                graphicsBackend = (drivers ?? MacOSGraphicsDrivers.CreateDefault()).Create(this.options.Backend, Registry, this, inputSource);
                window.Title = $"{this.options.Title} - {graphicsBackend.Name}";
                window.ContentView = graphicsBackend.View;
                window.MakeFirstResponder(graphicsBackend.View);
                UpdateDrawableSize(graphicsBackend.DrawableSize);
                TextInputHandler.AttachView(graphicsBackend.View);
                graphicsBackend.View.CursorRefreshRequested = () => runtime?.Cursor.Refresh();
                var resourceDirectory = NSBundle.MainBundle.ResourcePath;
                runtime = AppHostServices.Create(createApp, new(graphicsBackend.GraphicsDriver, inputSource, Registry, SetCursor)
                {
                    TextInput = TextInputHandler,
                    Audio = audio,
                    MusicDecoders = musicDecoders,
                    Loop = loop,
                    Presentation = new PresentationHost
                    {
                        InitialRate = RenderRate.Cap(this.options.MaxFramesPerSecond),
                        CallbackDriven = true,
                        Configure = mode => graphicsBackend is IMacPresentation presentation
                            ? presentation.Configure(mode) : PresentationSupport.System("External macOS renderer."),
                        SetRate = _ => ConfigureCallbackRate(),
                        BeginDraw = graphicsBackend.BeginFrame
                    },
                    OpenMicrophoneAsync = AppleMicrophone.OpenAsync,
                    SystemLanguageProvider = static () => NSLocale.PreferredLanguages.FirstOrDefault(),
                    Speech = new(static () => AppleAccessibilitySpeech.IsSupported, static _ => AppleAccessibilitySpeech.GetVoicesAsync(), AppleAccessibilitySpeech.CreateOutput),
                    Storage = storage,
                    Notifications = AppleNotifications.GetService(),
                    Interaction = MacOSInteraction.Create(),
                    ResourceFilesWorkerSafe = true,
                    OpenResourceFile = path => File.OpenRead(Path.Combine(resourceDirectory, path))
                });
                runtime.Resize(DrawableWidth, DrawableHeight, this.options.Width, this.options.Height);
                if (!this.options.UseNativeFullScreen && window is MacOSGameWindow gameWindow)
                    gameWindow.BorderlessFullScreenHost = this;
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, Dispose);
            }
        }

        public bool IsActive { get; private set; } = true;
        public string GraphicsBackendName => graphicsBackend.Name;
        public nint WindowHandle => window.Handle;
        public int BackBufferWidth => DrawableWidth;
        public int BackBufferHeight => DrawableHeight;
        public bool IsRenderThread => loop.CheckAccess();
        public int DrawableWidth => drawableWidth;
        public int DrawableHeight => drawableHeight;

        public nfloat BackingScaleFactor
        {
            get
            {
                nfloat scale = window.Screen?.BackingScaleFactor ?? NSScreen.MainScreen?.BackingScaleFactor ?? 1;
                return scale > 0 ? scale : 1;
            }
        }

        public int DisplayWidth
        {
            get
            {
                NSScreen screen = window.Screen ?? NSScreen.MainScreen;
                return screen == null ? DrawableWidth : Math.Max(1, (int)Math.Round(screen.Frame.Width * screen.BackingScaleFactor));
            }
        }

        public int DisplayHeight
        {
            get
            {
                NSScreen screen = window.Screen ?? NSScreen.MainScreen;
                return screen == null ? DrawableHeight : Math.Max(1, (int)Math.Round(screen.Frame.Height * screen.BackingScaleFactor));
            }
        }

        public bool CanToggleFullScreen => true;
        private bool IsNativeFullScreen => (window.StyleMask & NSWindowStyle.FullScreenWindow) != 0;
        public bool IsFullScreen => customFullScreen || IsNativeFullScreen;

        public void Start()
        {
            if (initialized)
            {
                return;
            }

            try
            {
                audioEngineConfigurationObserver ??= NSNotificationCenter.DefaultCenter.AddObserver(AVAudioEngine.ConfigurationChangeNotification, _ => OnAudioEngineConfigurationChanged());
                screenParametersObserver ??= NSNotificationCenter.DefaultCenter.AddObserver(
                    NSApplication.DidChangeScreenParametersNotification, _ => RefreshFullScreenFrame());
                windowScreenObserver ??= NSNotificationCenter.DefaultCenter.AddObserver(
                    NSWindow.DidChangeScreenNotification, _ => RefreshFullScreenFrame(), window);
                if (options.StartFullScreen && !IsFullScreen) SetFullScreen(true);
                if (clientBoundsChanged) ResizeRuntime();
                audio?.Start();
                runtime.Initialize();
                accessibility = new(runtime, graphicsBackend.View);
                stopwatch.Start();
                lastFrameSeconds = stopwatch.Elapsed.TotalSeconds;
                initialized = true;
                graphicsBackend.Start();
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, Dispose);
            }
        }

        private void OnAudioEngineConfigurationChanged()
        {
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (disposed || !initialized)
                {
                    return;
                }

                audioRouteChangePending = true;
                RecoverAudioForRouteChange();
            });
        }

        private void RecoverAudioForRouteChange()
        {
            try
            {
                bool restarted = audio?.ReconfigureForRouteChange() == true;
                audioRouteChangePending = false;
                if (restarted)
                {
                    System.Diagnostics.Trace.WriteLine("[macOS] Stopped audio engine recovered after configuration change.");
                }
            }
            catch (Exception exception)
            {
                // Preserve the pending request so foreground activation can retry.
                System.Diagnostics.Trace.WriteLine($"Failed to recover macOS audio route: {exception.Message}");
            }
        }

        public void DrawFrame()
        {
            if (!initialized || disposed)
            {
                return;
            }

            UpdateAndDraw();
        }

        public void SetActive(bool active)
        {
            if (disposed) return;
            UpdateFullScreenPresentation(active);
            if (IsActive == active) return;

            IsActive = active;
            runtime.SetActive(active);
            if (!active)
            {
                graphicsBackend.View.CancelDirectTouch();
                inputSource.OnWindowLeave();
                return;
            }

            if (initialized && audioRouteChangePending)
            {
                RecoverAudioForRouteChange();
            }

            ResetFrameTiming();
        }

        public void RequestExit()
        {
            NSApplication.SharedApplication.Terminate(null);
        }

        public void SetPreferredWindowSize(int width, int height)
        {
            if (width <= 0 || height <= 0 || IsFullScreen)
            {
                return;
            }

            window.SetContentSize(new CGSize(width / BackingScaleFactor, height / BackingScaleFactor));
            clientBoundsChanged = true;
        }

        public void SetFullScreen(bool isFullScreen)
        {
            if (disposed) return;
            if (!NSThread.IsMain)
            {
                InvokeOnMainThread(() => SetFullScreen(isFullScreen));
                return;
            }
            if (IsFullScreen == isFullScreen) return;

            // An external caller can still supply its own NSWindow. Preserve the
            // AppKit path there unless the window supports borderless keyboard focus.
            if (options.UseNativeFullScreen || window is not MacOSGameWindow gameWindow || IsNativeFullScreen)
            {
                if (window is MacOSGameWindow nativeWindow)
                    nativeWindow.ToggleNativeFullScreen();
                else
                    window.ToggleFullScreen(null);
            }
            else if (isFullScreen)
            {
                NSScreen? screen = GetWindowScreen();
                if (screen == null) return;
                windowedFrame = window.Frame;
                windowedStyle = window.StyleMask;
                customFullScreen = true;
                UpdateFullScreenPresentation(NSApplication.SharedApplication.Active);
                window.StyleMask = NSWindowStyle.Borderless;
                window.SetFrame(screen.Frame, true);
                window.MakeFirstResponder(graphicsBackend.View);
            }
            else
            {
                customFullScreen = false;
                UpdateFullScreenPresentation(false);
                window.StyleMask = windowedStyle;
                window.SetFrame(windowedFrame, true);
                window.MakeFirstResponder(graphicsBackend.View);
            }
            UpdateDrawableSize(graphicsBackend.DrawableSize);
            clientBoundsChanged = true;
        }

        private void ConfigureCallbackRate()
        {
            if (graphicsBackend is not IMacPresentation presentation) return;
            int maximum = OperatingSystem.IsMacOSVersionAtLeast(12)
                ? (int)(GetWindowScreen()?.MaximumFramesPerSecond ?? 0) : 0;
            presentation.SetRate(runtime.Presentation.PreferredCallbackRate(maximum > 0 ? maximum : 120));
        }

        private void RefreshFullScreenFrame()
        {
            if (disposed) return;
            runtime.Presentation.DisplayChanged();
            if (!customFullScreen) return;
            if (GetWindowScreen() is { } screen && !window.Frame.Equals(screen.Frame))
                window.SetFrame(screen.Frame, true);
            clientBoundsChanged = true;
        }

        private NSScreen? GetWindowScreen()
        {
            if (window.Screen is { } current) return current;

            // AppKit can report no screen when the window is entirely off the desktop.
            CGRect frame = window.Frame;
            NSScreen? nearest = null;
            double bestDistance = double.PositiveInfinity;
            foreach (var screen in NSScreen.Screens)
            {
                CGRect bounds = screen.Frame;
                double dx = Math.Max(0, Math.Max(frame.X - (bounds.X + bounds.Width), bounds.X - (frame.X + frame.Width)));
                double dy = Math.Max(0, Math.Max(frame.Y - (bounds.Y + bounds.Height), bounds.Y - (frame.Y + frame.Height)));
                double distance = dx * dx + dy * dy;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    nearest = screen;
                }
            }
            return nearest;
        }

        private void UpdateFullScreenPresentation(bool active)
        {
            var application = NSApplication.SharedApplication;
            if (active && customFullScreen)
            {
                if (previousPresentationOptions != null) return;
                previousPresentationOptions = application.PresentationOptions;
                application.PresentationOptions = NSApplicationPresentationOptions.AutoHideDock |
                    NSApplicationPresentationOptions.AutoHideMenuBar;
            }
            else if (previousPresentationOptions is { } previous)
            {
                previousPresentationOptions = null;
                application.PresentationOptions = previous;
            }
        }

        private UiThickness GetFullScreenSafeAreaInsets()
        {
            if (!customFullScreen || window.Screen is not { } screen)
                return UiThickness.Zero;

            var native = screen.SafeAreaInsets;
            var view = graphicsBackend.View;
            CGRect content = window.ConvertRectToScreen(view.ConvertRectToView(view.Bounds, null));
            return MacOSScreenSafeArea.ToDrawable(ToUiRect(screen.Frame),
                new UiThickness((float)native.Left, (float)native.Top, (float)native.Right, (float)native.Bottom),
                ToUiRect(content), DrawableWidth, DrawableHeight);

            static UiRect ToUiRect(CGRect rect) => new((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height);
        }

        private void ResizeRuntime()
        {
            clientBoundsChanged = false;
            runtime.Resize(DrawableWidth, DrawableHeight, options.Width, options.Height, GetFullScreenSafeAreaInsets());
        }

        public void ToggleFullScreen()
        {
            SetFullScreen(!IsFullScreen);
        }

        public void SetSystemCursor(MouseCursorType cursorType)
        {
            graphicsBackend?.SetSystemCursor(cursorType);
        }

        public void SetCursorRgba(byte[] rgba, int width, int height, int hotSpotX, int hotSpotY)
        {
            if (!disposed)
            {
                graphicsBackend.SetCursorRgba(rgba, width, height, hotSpotX, hotSpotY);
            }
        }

        public void InvokeOnMainThread(Action action)
        {
            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            if (NSThread.IsMain)
            {
                action();
                return;
            }

            NSApplication.SharedApplication.InvokeOnMainThread(action);
        }

        public T InvokeOnMainThread<T>(Func<T> action)
        {
            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }

            if (NSThread.IsMain)
            {
                return action();
            }

            T result = default!;
            Exception? exception = null;
            NSApplication.SharedApplication.InvokeOnMainThread(() =>
            {
                try
                {
                    result = action();
                }
                catch (Exception ex)
                {
                    exception = ex;
                }
            });
            if (exception != null)
            {
                throw exception;
            }

            return result;
        }

        public void OnDrawableSizeWillChange(CGSize size)
        {
            UpdateDrawableSize(size);
            graphicsBackend.OnDrawableSizeChanged();
            clientBoundsChanged = true;
        }

        private void UpdateDrawableSize(CGSize size)
        {
            drawableWidth = Math.Max(1, (int)Math.Round(size.Width));
            drawableHeight = Math.Max(1, (int)Math.Round(size.Height));
        }

        public void InvokeOnRenderThread(Action action) => loop.Invoke(action);

        public T InvokeOnRenderThread<T>(Func<T> action) => loop.Invoke(action);

        private void WakeLoop()
        {
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (!disposed)
                {
                    if (IsActive)
                    {
                        graphicsBackend?.MakeCurrent();
                    }
                    loop.Pump();
                }
            });
        }

        private void SetCursor(CursorRequest request)
        {
            ReadOnlyMemory<byte> pngBytes = request.Png;
            int width = request.Width, height = request.Height;
            MouseCursorType cursorType = request.Type;
            InvokeOnMainThread(() =>
            {
                if (pngBytes.IsEmpty)
                {
                    SetSystemCursor(cursorType);
                    return;
                }

                StbImageSharp.ImageResult image = StbImageSharp.ImageResult.FromMemory(pngBytes.ToArray(), StbImageSharp.ColorComponents.RedGreenBlueAlpha);
                if (image.Width != width || image.Height != height)
                {
                    throw new ArgumentException("Cursor dimensions do not match image.");
                }

                byte[] rgba = image.Data;
                for (int i = 0; i < rgba.Length; i += 4)
                {
                    int alpha = rgba[i + 3];
                    rgba[i] = (byte)((rgba[i] * alpha + 127) / 255);
                    rgba[i + 1] = (byte)((rgba[i + 1] * alpha + 127) / 255);
                    rgba[i + 2] = (byte)((rgba[i + 2] * alpha + 127) / 255);
                }

                int hotSpotX = request.HotSpotX, hotSpotY = request.HotSpotY;
                SetCursorRgba(rgba, width, height, hotSpotX, hotSpotY);
            });
        }

        private void UpdateAndDraw()
        {
            double totalSeconds = stopwatch.Elapsed.TotalSeconds;
            double elapsed = Math.Max(0, totalSeconds - lastFrameSeconds);
            lastFrameSeconds = totalSeconds;
            bool drew = false;
            try
            {
                if (clientBoundsChanged)
                {
                    ResizeRuntime();
                }

                drew = runtime.Tick(TimeSpan.FromSeconds(elapsed));
                if (!runtime.IsDisposed) accessibility?.Update(BackBufferWidth, BackBufferHeight, runtime.IsActive);
                if (runtime.ExitRequested)
                {
                    RequestExit();
                }
            }
            finally
            {
                if (drew && !runtime.IsDisposed)
                {
                    long start = System.Diagnostics.Stopwatch.GetTimestamp();
                    graphicsBackend.Present();
                    runtime.Presentation.Submitted(start);
                }
            }
        }

        private void ResetFrameTiming()
        {
            lastFrameSeconds = stopwatch.Elapsed.TotalSeconds;
        }

        public void Dispose()
        {
            loop.VerifyAccess();
            if (disposed)
            {
                return;
            }

            disposed = true;
            DisposalBatch cleanup = new();
            cleanup.Dispose(accessibility);
            cleanup.Run(() => UpdateFullScreenPresentation(false));
            if (window is MacOSGameWindow gameWindow) gameWindow.BorderlessFullScreenHost = null;
            if (screenParametersObserver != null)
            {
                cleanup.Run(() => NSNotificationCenter.DefaultCenter.RemoveObserver(screenParametersObserver));
                cleanup.Run(() => screenParametersObserver.Dispose());
                screenParametersObserver = null;
            }
            if (windowScreenObserver != null)
            {
                cleanup.Run(() => NSNotificationCenter.DefaultCenter.RemoveObserver(windowScreenObserver));
                cleanup.Run(() => windowScreenObserver.Dispose());
                windowScreenObserver = null;
            }
            if (audioEngineConfigurationObserver != null)
            {
                cleanup.Run(() => NSNotificationCenter.DefaultCenter.RemoveObserver(audioEngineConfigurationObserver));
                cleanup.Run(() => audioEngineConfigurationObserver.Dispose());
                audioEngineConfigurationObserver = null;
            }

            cleanup.Run(() => runtime?.Dispose());
            cleanup.Dispose(loop);
            cleanup.Run(() => graphicsBackend?.Dispose());
            cleanup.Run(() => audio?.Dispose());
            cleanup.ThrowIfFailed("Platform host cleanup failed.");
        }
    }
}
