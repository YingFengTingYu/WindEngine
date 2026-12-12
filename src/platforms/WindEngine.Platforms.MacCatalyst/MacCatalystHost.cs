using WindEngine.Audio.Decoding;
using WindEngine.Platforms.MacCatalyst.Audio;
using WindEngine.Graphics.Metal;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Platforms.MacCatalyst
{
    using CoreAnimation;
    using CoreGraphics;
    using Foundation;
    using WindEngine;
    using System.Diagnostics;
    using AVFoundation;
    using UIKit;
    using WindEngine.Platforms.Apple;

    public sealed class MacCatalystHost : IMetalGraphicsHost, IGraphicsDriverHost, IDisposable
    {
        private const int LowPowerPresentationFramesPerSecond = 60;
        private readonly UIWindow window;
        private readonly MacCatalystGameViewController controller;
        private readonly MacCatalystInputSource inputSource;
        private readonly MacCatalystNativeTextInputHandler textInputHandler;
        private readonly CADisplayLink displayLink;
        private readonly AppleAudioEngine audio;
        private readonly MacCatalystHostOptions options;
        private readonly AppleGravityInput? gravityInput;
        public IRegistry Registry { get; }
        public App Application => runtime;

        public event Action ExitRequested;
        private readonly List<NSObject> applicationObservers = [];
        private readonly IMacCatalystGraphicsBackend graphicsBackend;
        private readonly App runtime;
        private AppleAccessibility? accessibility;
        private readonly AppLoop loop = new();
        private readonly int preferredPresentationFramesPerSecond;
        private NSObject? audioInterruptionObserver;
        private int configuredPresentationFramesPerSecond;
        private bool disposed;
        private bool initialized;
        private bool audioRouteChangePending;
        private bool clientBoundsChanged = true;
        private bool safeAreaChanged = true;
        private int drawableWidth = 1;
        private int drawableHeight = 1;
        private double lastDisplayTargetSeconds;
        private double presentationTotalSeconds;
        private double pendingFrameTotalSeconds;
        private double pendingFrameElapsedSeconds;
        private bool displayLinkFramePending;
        public MacCatalystHost(UIWindow window, MacCatalystGameViewController controller, MacCatalystInputSource inputSource, MacCatalystNativeTextInputHandler textInputHandler, Func<AppHostServices, App> createApp, MacCatalystHostOptions options = null, MacCatalystGraphicsDrivers drivers = null, IRegistry registry = null, MusicDecoderRegistry musicDecoders = null)
        {
            this.window = window ?? throw new ArgumentNullException(nameof(window));
            this.controller = controller ?? throw new ArgumentNullException(nameof(controller));
            this.inputSource = inputSource ?? throw new ArgumentNullException(nameof(inputSource));
            this.textInputHandler = textInputHandler ?? throw new ArgumentNullException(nameof(textInputHandler));
            this.options = options ?? new MacCatalystHostOptions();
            if (this.options.MaxFramesPerSecond is < 0 or > 1000)
            {
                throw new ArgumentOutOfRangeException(nameof(options));
            }

            var previous = new AppleRegistry();
            var storage = AppleGameStorage.Create(previous);
            Registry = registry ?? new UserDataRegistry(storage.UserData, previous);
            loop.SetWakeCallback(WakeLoop);
            try
            {
                if (this.options.EnableGravity)
                {
                    gravityInput = new AppleGravityInput(this.window);
                    inputSource.GravityInput = gravityInput;
                }
                if (this.options.EnableAudio)
                {
                    ConfigureAudioSession();
                    audio = new AppleAudioEngine();
                }

                graphicsBackend = (drivers ?? MacCatalystGraphicsDrivers.CreateDefault()).Create(this.options.Backend, Registry, this, inputSource, textInputHandler);
                controller.SetGameView(graphicsBackend.View);
                UpdateDrawableSize(graphicsBackend.DrawableSize);
                var resourceDirectory = NSBundle.MainBundle.ResourcePath;
                runtime = createApp(new AppHostServices(graphicsBackend.GraphicsDriver, inputSource, Registry, SetCursor, textInputHandler, audio, musicDecoders, loop) { OpenMicrophoneAsync = AppleMicrophone.OpenAsync, SystemLanguageProvider = static () => NSLocale.PreferredLanguages.FirstOrDefault(), Speech = new(static () => AppleAccessibilitySpeech.IsSupported, static _ => AppleAccessibilitySpeech.GetVoicesAsync(), AppleAccessibilitySpeech.CreateOutput), Storage = storage, Notifications = AppleNotifications.GetService(), Interaction = new AppleInteraction(controller, loop).Create(), ResourceFilesWorkerSafe = true, OpenResourceFile = path => File.OpenRead(Path.Combine(resourceDirectory, path)) });
                runtime.Resize(DrawableWidth, DrawableHeight, this.options.Width, this.options.Height);
                preferredPresentationFramesPerSecond = GetPreferredPresentationFramesPerSecond();
                // Keep one Godot-style display link in charge of both renderers so their timing and
                // lifecycle behavior cannot diverge.
                displayLink = CADisplayLink.Create(OnDisplayLink);
                displayLink.Paused = true;
                ConfigureDisplayLinkFrameRate();
                displayLink.AddToRunLoop(NSRunLoop.Main, NSRunLoopMode.Common);
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, Dispose);
            }
        }

        public bool IsActive { get; private set; }
        public MacCatalystNativeTextInputHandler TextInputHandler => textInputHandler;
        public nint WindowHandle => 0;
        public int BackBufferWidth => DrawableWidth;
        public int BackBufferHeight => DrawableHeight;
        public bool IsRenderThread => loop.CheckAccess();
        public int DrawableWidth => drawableWidth;
        public int DrawableHeight => drawableHeight;

        public nfloat ContentScaleFactor
        {
            get
            {
                nfloat scale = graphicsBackend.View.ContentScaleFactor;
                return scale > 0 ? scale : 1;
            }
        }

        public int DisplayWidth
        {
            get
            {
                CGRect bounds = window.Screen?.NativeBounds ?? UIScreen.MainScreen.NativeBounds;
                return Math.Max(1, (int)Math.Round(bounds.Width));
            }
        }

        public int DisplayHeight
        {
            get
            {
                CGRect bounds = window.Screen?.NativeBounds ?? UIScreen.MainScreen.NativeBounds;
                return Math.Max(1, (int)Math.Round(bounds.Height));
            }
        }

        public bool IsFullScreen
        {
            get
            {
                var screen = window.WindowScene?.Screen;
                if (screen == null || window.Bounds.IsEmpty) return false;
                var frame = window.ConvertRectToCoordinateSpace(window.Bounds, screen.CoordinateSpace);
                return frame.Contains(screen.Bounds);
            }
        }

        public void Start()
        {
            if (initialized || disposed || !IsActive)
            {
                return;
            }

            try
            {
                BeginObservingApplicationState();
                ConfigureAudioSession();
                audio?.Start();
                inputSource.SetTouchDisplaySize(DrawableWidth, DrawableHeight);
                runtime.Initialize();
                accessibility = new(runtime, graphicsBackend.View);
                ResetFrameTiming();
                initialized = true;
                graphicsBackend.SetActive(true);
                displayLink.Paused = false;
                System.Diagnostics.Trace.WriteLine($"[iOS] CADisplayLink requested {configuredPresentationFramesPerSecond} FPS " + $"(lowPowerMode={NSProcessInfo.ProcessInfo.LowPowerModeEnabled}).");
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, Dispose);
            }
        }

        public void DrawFrame()
        {
            if (!initialized || disposed || !IsActive || !displayLinkFramePending)
            {
                return;
            }

            UpdateAndDraw(pendingFrameTotalSeconds, pendingFrameElapsedSeconds);
        }

        public void SetActive(bool active)
        {
            if (disposed || IsActive == active)
            {
                return;
            }

            IsActive = active;
            gravityInput?.SetActive(active);
            if (!initialized)
            {
                return;
            }

            if (!active)
            {
                displayLink.Paused = true;
                graphicsBackend.SetActive(false);
                inputSource.OnWindowLeave();
                textInputHandler.StopTextInput();
                runtime.SetActive(false);
                PauseAudioEngine();
                return;
            }

            runtime.SetActive(true);
            textInputHandler.RestoreGameFocus();
            ResumeAudioForForeground();
            ConfigureDisplayLinkFrameRate();
            ResetFrameTiming();
            graphicsBackend.SetActive(true);
            displayLink.Paused = false;
        }

        public void RequestExit()
        {
            SetActive(false);
            Registry.Flush();
            ExitRequested?.Invoke();
        }

        public void SetPreferredWindowSize(int width, int height)
        {
            clientBoundsChanged = true;
        }

        public void SetFullScreen(bool isFullScreen)
        {
        }

        public void ToggleFullScreen()
        {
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

        public void OnDrawableSizeWillChange(CGSize size)
        {
            int previousWidth = DrawableWidth;
            int previousHeight = DrawableHeight;
            UpdateDrawableSize(size);
            if (previousWidth == DrawableWidth && previousHeight == DrawableHeight)
            {
                return;
            }

            graphicsBackend.OnDrawableSizeChanged();
            inputSource.SetTouchDisplaySize(DrawableWidth, DrawableHeight);
            clientBoundsChanged = true;
        }

        public void OnViewLayoutChanged()
        {
            OnDrawableSizeWillChange(graphicsBackend.DrawableSize);
            safeAreaChanged = true;
        }

        private void UpdateDrawableSize(CGSize size)
        {
            drawableWidth = Math.Max(1, (int)Math.Round(size.Width));
            drawableHeight = Math.Max(1, (int)Math.Round(size.Height));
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

            UIApplication.SharedApplication.InvokeOnMainThread(action);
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
            UIApplication.SharedApplication.InvokeOnMainThread(() =>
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

        public void InvokeOnRenderThread(Action action) => loop.Invoke(action);

        public T InvokeOnRenderThread<T>(Func<T> action) => loop.Invoke(action);

        private void WakeLoop()
        {
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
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

        private void UpdateAndDraw(double totalSeconds, double elapsedSeconds)
        {
            graphicsBackend.BeginFrame();
            try
            {
                if (clientBoundsChanged)
                {
                    runtime.Resize(DrawableWidth, DrawableHeight, options.Width, options.Height,
                        AppleWindowSafeArea.GetInsets(graphicsBackend.View, DrawableWidth, DrawableHeight));
                    clientBoundsChanged = false;
                    safeAreaChanged = false;
                }
                else if (safeAreaChanged)
                {
                    runtime.SetSafeAreaInsets(AppleWindowSafeArea.GetInsets(graphicsBackend.View, DrawableWidth, DrawableHeight));
                    safeAreaChanged = false;
                }

                runtime.Tick(TimeSpan.FromSeconds(elapsedSeconds));
                accessibility?.Update(BackBufferWidth, BackBufferHeight, runtime.IsActive);
                if (runtime.ExitRequested)
                {
                    RequestExit();
                }
            }
            finally
            {
                graphicsBackend.Present();
            }
        }

        private bool ConfigureAudioSession()
        {
            if (!options.EnableAudio)
            {
                return true;
            }

            AVAudioSession session = AVAudioSession.SharedInstance();
            session.SetCategory(AVAudioSessionCategory.Playback, AVAudioSessionCategoryOptions.MixWithOthers);
            if (Registry.GetBool("audio.lowLatency") ?? false)
            {
                bool configured = session.SetPreferredIOBufferDuration(0.005, out NSError? bufferError);
                if (!configured)
                {
                    System.Diagnostics.Trace.WriteLine($"Failed to configure low-latency iOS audio buffer: {bufferError?.LocalizedDescription ?? "Unknown error"}");
                }
            }

            bool activated = session.SetActive(true, out NSError? activeError);
            if (!activated)
            {
                string errorMessage = activeError?.LocalizedDescription ?? "Unknown error";
                System.Diagnostics.Trace.WriteLine($"Failed to activate iOS audio session: {errorMessage}");
            }

            return activated;
        }

        private void BeginObservingApplicationState()
        {
            NSNotificationCenter notificationCenter = NSNotificationCenter.DefaultCenter;
            applicationObservers.Add(notificationCenter.AddObserver(UIApplication.WillTerminateNotification, _ => EnterBackground()));
            applicationObservers.Add(notificationCenter.AddObserver(NSProcessInfo.PowerStateDidChangeNotification, _ => OnPowerStateDidChange()));
            audioInterruptionObserver = AVAudioSession.Notifications.ObserveInterruption(OnAudioSessionInterruption);
            // A session route change does not necessarily stop playback. Only recover
            // when AVAudioEngine has processed the hardware configuration change.
            applicationObservers.Add(notificationCenter.AddObserver(AVAudioEngine.ConfigurationChangeNotification, _ => OnAudioEngineConfigurationChanged()));
        }

        private void OnAudioEngineConfigurationChanged()
        {
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (disposed || !initialized)
                {
                    return;
                }

                // Keep this pending when Control Center or the background pauses the game.
                audioRouteChangePending = true;
                if (IsActive)
                {
                    RecoverAudioForRouteChange();
                }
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
                    System.Diagnostics.Trace.WriteLine("[iOS] Stopped audio engine recovered after configuration change.");
                }
            }
            catch (Exception exception)
            {
                // Preserve the pending request so foreground activation can retry.
                System.Diagnostics.Trace.WriteLine($"Failed to recover iOS audio route: {exception.Message}");
            }
        }

        private void OnPowerStateDidChange()
        {
            // Apple posts this notification on a global dispatch queue, but CADisplayLink belongs to
            // the main run loop and must only be reconfigured there.
            if (!NSThread.IsMain)
            {
                UIApplication.SharedApplication.BeginInvokeOnMainThread(OnPowerStateDidChange);
                return;
            }

            if (disposed)
            {
                return;
            }

            int previousFramesPerSecond = configuredPresentationFramesPerSecond;
            ConfigureDisplayLinkFrameRate();
            if (configuredPresentationFramesPerSecond == previousFramesPerSecond)
            {
                return;
            }

            ResetFrameTiming();
            System.Diagnostics.Trace.WriteLine($"[iOS] CADisplayLink changed to {configuredPresentationFramesPerSecond} FPS " + $"(lowPowerMode={NSProcessInfo.ProcessInfo.LowPowerModeEnabled}).");
        }

        internal void EnterBackground()
        {
            if (disposed)
            {
                return;
            }

            SetActive(false);
            if (!initialized)
            {
                return;
            }

            PauseAudioEngine();
            DeactivateAudioSession();
        }

        private void OnAudioSessionInterruption(object? sender, AVAudioSessionInterruptionEventArgs eventArgs)
        {
            if (eventArgs.InterruptionType == AVAudioSessionInterruptionType.Began)
            {
                // iOS can deliver the suspension interruption only after the app is running again.
                // Treat that delayed notification as a request to reactivate instead of pausing the
                // audio engine a second time after returning to the foreground.
                if (eventArgs.WasSuspended == true && IsActive)
                {
                    ResumeAudioForForeground();
                    return;
                }

                PauseAudioEngine();
                DeactivateAudioSession();
                return;
            }

            if (IsActive)
            {
                ResumeAudioForForeground();
            }
        }

        private void PauseAudioEngine()
        {
            try
            {
                audio?.SuspendForBackground();
            }
            catch (Exception exception)
            {
                System.Diagnostics.Trace.WriteLine($"Failed to pause iOS audio engine: {exception.Message}");
            }
        }

        private static void DeactivateAudioSession()
        {
            try
            {
                AVAudioSession session = AVAudioSession.SharedInstance();
                session.SetActive(false, AVAudioSessionSetActiveOptions.NotifyOthersOnDeactivation, out NSError? inactiveError);
                if (inactiveError != null)
                {
                    System.Diagnostics.Trace.WriteLine($"Failed to deactivate iOS audio session: {inactiveError.LocalizedDescription}");
                }
            }
            catch (Exception exception)
            {
                // Phone calls can take ownership of the audio session before this callback runs.
                System.Diagnostics.Trace.WriteLine($"Failed to deactivate iOS audio session: {exception.Message}");
            }
        }

        private void ResumeAudioForForeground()
        {
            try
            {
                if (!ConfigureAudioSession())
                {
                    return;
                }

                if (audioRouteChangePending)
                {
                    RecoverAudioForRouteChange();
                }
                else
                {
                    audio?.ResumeFromBackground();
                }
            }
            catch (Exception exception)
            {
                // An audio route may still be unavailable immediately after a call. Keep the game alive;
                // subsequent activations can retry instead of terminating the entire process.
                System.Diagnostics.Trace.WriteLine($"Failed to resume iOS audio session: {exception.Message}");
            }
        }

        private void ResetFrameTiming()
        {
            lastDisplayTargetSeconds = 0.0;
            pendingFrameElapsedSeconds = 0.0;
            pendingFrameTotalSeconds = presentationTotalSeconds;
            displayLinkFramePending = false;
        }

        private void OnDisplayLink()
        {
            if (!initialized || disposed || !IsActive)
            {
                return;
            }

            // Target timestamps follow the presentation cadence without feeding main-run-loop
            // callback arrival jitter back into the fixed-step accumulator.
            double targetSeconds = displayLink.TargetTimestamp;
            if (!double.IsFinite(targetSeconds) || targetSeconds <= 0.0)
            {
                targetSeconds = displayLink.Timestamp;
            }

            double elapsedSeconds;
            if (lastDisplayTargetSeconds > 0.0 && targetSeconds > lastDisplayTargetSeconds)
            {
                elapsedSeconds = targetSeconds - lastDisplayTargetSeconds;
            }
            else
            {
                elapsedSeconds = displayLink.TargetTimestamp - displayLink.Timestamp;
                if (!double.IsFinite(elapsedSeconds) || elapsedSeconds <= 0.0)
                {
                    elapsedSeconds = 1.0 / preferredPresentationFramesPerSecond;
                }
            }

            lastDisplayTargetSeconds = targetSeconds;
            pendingFrameElapsedSeconds = Math.Max(0, elapsedSeconds);
            presentationTotalSeconds += pendingFrameElapsedSeconds;
            pendingFrameTotalSeconds = presentationTotalSeconds;
            displayLinkFramePending = true;
            try
            {
                graphicsBackend.DrawFrame();
            }
            finally
            {
                displayLinkFramePending = false;
            }
        }

        private int GetPreferredPresentationFramesPerSecond()
        {
#pragma warning disable CA1422
            nint displayMaximumFramesPerSecond = window.Screen?.MaximumFramesPerSecond ?? UIScreen.MainScreen.MaximumFramesPerSecond;
#pragma warning restore CA1422
            int displayRate = Math.Max(1, (int)displayMaximumFramesPerSecond);
            return options.MaxFramesPerSecond == 0 ? displayRate : Math.Min(displayRate, options.MaxFramesPerSecond);
        }

        private void ConfigureDisplayLinkFrameRate()
        {
            configuredPresentationFramesPerSecond = NSProcessInfo.ProcessInfo.LowPowerModeEnabled ? Math.Min(LowPowerPresentationFramesPerSecond, preferredPresentationFramesPerSecond) : preferredPresentationFramesPerSecond;
            if (OperatingSystem.IsMacCatalystVersionAtLeast(15))
            {
                // The simulation runs at 100 Hz without render interpolation. Request one stable
                // cadence instead of allowing ProMotion to move between 60 Hz and 100 Hz.
                displayLink.PreferredFrameRateRange = CAFrameRateRange.Create(configuredPresentationFramesPerSecond, configuredPresentationFramesPerSecond, configuredPresentationFramesPerSecond);
                return;
            }

            displayLink.PreferredFramesPerSecond = configuredPresentationFramesPerSecond;
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            DisposalBatch cleanup = new();
            cleanup.Dispose(accessibility);
            NSNotificationCenter notificationCenter = NSNotificationCenter.DefaultCenter;
            foreach (NSObject observer in applicationObservers)
            {
                cleanup.Run(() => notificationCenter.RemoveObserver(observer));
                cleanup.Run(() => observer.Dispose());
            }

            cleanup.Run(() => applicationObservers.Clear());
            if (audioInterruptionObserver != null)
            {
                cleanup.Run(() => notificationCenter.RemoveObserver(audioInterruptionObserver));
                cleanup.Run(() => audioInterruptionObserver.Dispose());
                audioInterruptionObserver = null;
            }

            if (displayLink != null)
            {
                cleanup.Run(() => displayLink.Paused = true);
            }

            cleanup.Run(() => displayLink?.Invalidate());
            cleanup.Run(() => runtime?.Dispose());
            inputSource.GravityInput = null;
            cleanup.Dispose(gravityInput);
            cleanup.Dispose(loop);
            cleanup.Run(() => textInputHandler.Dispose());
            cleanup.Run(() => graphicsBackend?.Dispose());
            cleanup.Run(() => displayLink?.Dispose());
            cleanup.Run(() => audio?.Dispose());
            cleanup.ThrowIfFailed("Platform host cleanup failed.");
        }
    }
}
