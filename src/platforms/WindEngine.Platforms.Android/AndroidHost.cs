using WindEngine.Platforms.Android.Input;
using WindEngine.Input;
using Application = WindEngine.App.Application;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Audio.Decoding;
using WindEngine.Platforms.Android.Audio;
using WindEngine.Graphics.Rendering;
using global::Android.Content.Res;
using global::Android.Graphics;
using global::Android.Views;
using WindEngine.Platforms.Android;
using WindEngine.UI.Geometry;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Android
{
    public unsafe sealed class AndroidHost : IGraphicsDriverHost, IGraphicsBudgetSource, IDisposable
    {
        GraphicsBudgetEstimate IGraphicsBudgetSource.EstimateBudget(long trackedBytes)
        {
            if (activity.GetSystemService(global::Android.Content.Context.ActivityService) is not global::Android.App.ActivityManager manager)
                return default;
            using var info = new global::Android.App.ActivityManager.MemoryInfo();
            manager.GetMemoryInfo(info);
            var estimate = GraphicsBudgetEstimate.FromSystemMemory(info.TotalMem);
            if (!info.LowMemory || estimate.Bytes <= 0) return estimate;
            return new(estimate.Bytes / 2, GraphicsBudgetSource.SystemMemory);
        }

        private string GetSystemLanguage()
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(33) &&
                activity.GetSystemService(global::Android.Content.Context.LocaleService) is global::Android.App.LocaleManager manager &&
                manager.SystemLocales.Get(0)?.ToLanguageTag() is string language)
            {
                return language;
            }

            return global::Android.Content.Res.Resources.System?.Configuration?.Locales?.Get(0)?.ToLanguageTag();
        }

        private const double NanosecondsToSeconds = 1.0 / 1_000_000_000.0;
        private readonly AndroidNativeInputSource inputSource = new();
        private readonly AndroidNativeTextInputHandler textInputHandler = new();
        private readonly Lock cursorCacheLock = new();
        private readonly EngineActivity activity;
        private readonly Func<AppHostServices, Application> createApp;
        private readonly AndroidHostOptions options;
        private readonly MusicDecoderRegistry musicDecoders;
        private readonly AndroidGraphicsDrivers drivers;
        private AndroidNativeAudioEngine audio;
        public IRegistry Registry { get; }

        private readonly AppLoop loop = new();
        private readonly Dictionary<(ReadOnlyMemory<byte> PngBytes, int Width, int Height, int HotSpotX, int HotSpotY), (Bitmap Bitmap, PointerIcon Icon)> cursorCache = [];
        private readonly Stopwatch stopwatch = new();
        private nint window;
        private View cursorView;
        private IAndroidGraphicsBackend graphicsBackend;
        private Application runtime;
        internal UiAccessibilityHost Accessibility { get; private set; }
        private bool clientBoundsChanged = true;
        private UiThickness safeAreaInsets;
        private bool disposed;
        private bool graphicsRecoveryRequested;
        private bool initialized;
        private bool exitRequested;
        private long lastFrameTimeNanos;
        private long nextDisplayCheck;
        private float frameRateVote;
        private float displayRate;
        private double lastFrameSeconds;
        private RenderDisplayOrientation interfaceOrientation = RenderDisplayOrientation.LandscapeLeft;
        internal AndroidHost(EngineActivity activity, Func<AppHostServices, Application> createApp, AndroidHostOptions options, AndroidGraphicsDrivers drivers, IRegistry registry, MusicDecoderRegistry musicDecoders, nint window, int width, int height)
        {
            this.activity = activity;
            inputSource.GravityInput = activity.GravityInput;
            this.createApp = createApp;
            this.options = options;
            this.drivers = drivers;
            this.musicDecoders = musicDecoders;
            Registry = registry;
            AttachSurface(window, width, height);
        }

        public Application Application => runtime;
        internal AndroidNativeTextInputHandler TextInputHandler => textInputHandler;
        public bool IsActive { get; private set; } = true;
        public bool ExitRequested => exitRequested;
        public bool GraphicsRecoveryRequested => graphicsRecoveryRequested;
        public bool HasSurface => graphicsBackend?.HasSurface == true;
        public int DrawableWidth { get; private set; }
        public nint WindowHandle => window;
        public int BackBufferWidth => DrawableWidth;
        public int DrawableHeight { get; private set; }
        public int BackBufferHeight => DrawableHeight;
        public int DisplayWidth => DrawableWidth;
        public int DisplayHeight => DrawableHeight;
        public bool IsFullScreen => !activity.InMultiWindow;
        public bool IsRenderThread => loop.CheckAccess();
        public RenderDisplayOrientation CurrentOrientation => interfaceOrientation == RenderDisplayOrientation.Portrait ? RenderDisplayOrientation.Portrait : RenderDisplayOrientation.LandscapeLeft;

        public void AttachSurface(nint window, int width, int height)
        {
            ThrowIfDisposed();
            DetachSurfaceResources();
            this.window = window;
            bool drawableSizeChanged = SetDrawableSize(width, height);
            inputSource.SetTouchDisplaySize(DrawableWidth, DrawableHeight);
            graphicsBackend?.AttachWindowSurface(window);
            if (drawableSizeChanged)
            {
                graphicsBackend?.OnDrawableSizeChanged();
            }

            clientBoundsChanged = true;
        }

        public void OnSurfaceCreated()
        {
            ThrowIfDisposed();
            loop.VerifyAccess();
            try
            {
                if (graphicsBackend == null)
                {
                    graphicsBackend = drivers.Create(options.Backend, Registry, this, window);
                }
                else
                {
                    if (!graphicsBackend.HasSurface && window != 0)
                    {
                        graphicsBackend.AttachWindowSurface(window);
                    }

                    graphicsBackend.PresentBootstrapFrame();
                }

                if (runtime == null)
                {
                    if (options.EnableAudio)
                    {
                        audio = new AndroidNativeAudioEngine(activity, Registry.GetBool("audio.lowLatency") ?? false);
                    }

                    var assetManager = activity.Assets;
                    runtime = AppHostServices.Create(createApp, new(graphicsBackend.GraphicsDriver, inputSource, Registry, SetCursor)
                    {
                        TextInput = textInputHandler,
                        Audio = audio,
                        MusicDecoders = musicDecoders,
                        Loop = loop,
                        Presentation = PresentationHost.System("Android Choreographer and the compositor control delivery. Surface frame rates are hints.",
                            setRate: SetFrameRateHint, refresh: () => displayRate),
                        OpenMicrophoneAsync = activity.OpenMicrophoneAsync,
                        SystemLanguageProvider = GetSystemLanguage,
                        Speech = new(static () => AndroidAccessibilitySpeech.IsSupported, static _ => AndroidAccessibilitySpeech.GetVoicesAsync(), AndroidAccessibilitySpeech.CreateOutput),
                        Storage = activity.Storage,
                        Notifications = activity.LocalNotifications.Service,
                        Interaction = activity.Interaction.Create(),
                        ResourceFilesWorkerSafe = true,
                        OpenResourceFile = path => new AndroidAssetStream(assetManager, System.IO.Path.GetFileName(path))
                    });
                    runtime.Resize(DrawableWidth, DrawableHeight, options.Width, options.Height, safeAreaInsets);
                    runtime.Initialize();
                    Accessibility = new(runtime);
                }

                if (!stopwatch.IsRunning)
                {
                    stopwatch.Start();
                }

                runtime.Presentation.SurfaceChanged();
                ResetFrameTiming();
                initialized = true;
                AndroidLog.Info("WindEngine", $"Android native surface initialized with {graphicsBackend.Name}.");
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, Dispose);
            }
        }

        public void OnSurfaceRendered(long frameTimeNanos)
        {
            if (disposed || exitRequested || graphicsBackend == null || !graphicsBackend.HasSurface)
            {
                return;
            }

            try
            {
                loop.VerifyAccess();
                graphicsBackend.MakeCurrent();
                loop.Pump();
                bool drew = initialized && !runtime.ExitRequested && UpdateAndDraw(frameTimeNanos);

                if (runtime.ExitRequested)
                {
                    RequestExit();
                }

                if (!drew || exitRequested) return;
                long start = Stopwatch.GetTimestamp();
                graphicsBackend.Flush();
                graphicsBackend.SwapBuffers();
                runtime.Presentation.Submitted(start);
            }
            catch (AndroidEglException ex)
            {
                if (ex.RequiresContextRebuild)
                {
                    if (RequestGraphicsContextRecovery(ex))
                    {
                        graphicsRecoveryRequested = true;
                        return;
                    }

                    throw;
                }

                if (ex.IsSurfaceInvalid)
                {
                    AndroidLog.Error("WindEngine", $"The EGL window surface is invalid ({ex.Message}); " + "waiting for Android to provide a new surface.");
                    runtime.Presentation.SurfaceChanged(true);
                    graphicsBackend.DestroySurface();
                    return;
                }

                throw;
            }
        }

        internal void SetSafeAreaInsets(UiThickness insets)
        {
            safeAreaInsets = insets;
            if (!clientBoundsChanged)
                runtime?.SetSafeAreaInsets(insets);
        }

        public void OnSurfaceChanged(int width, int height)
        {
            if (disposed)
            {
                return;
            }

            if (SetDrawableSize(width, height))
            {
                graphicsBackend?.OnDrawableSizeChanged();
            }
        }

        public void OnSurfaceDestroyed()
        {
            Pause();
            runtime?.Presentation.SurfaceChanged(true);
            DetachSurfaceResources();
        }

        public void Pause()
        {
            if (!IsActive)
            {
                return;
            }

            IsActive = false;
            if (frameRateVote != 0) SetFrameRateHint(RenderRate.FollowDisplay);
            inputSource.ResetInput();
            if (runtime is { IsDisposed: false }) runtime.SetActive(false);
            audio?.SuspendForBackground();
        }

        public void Resume()
        {
            if (IsActive)
            {
                return;
            }

            IsActive = true;
            ResetFrameTiming();
            runtime?.SetActive(true);
            if (runtime?.Presentation.Enabled == true) runtime.Presentation.DisplayChanged();
            audio?.ResumeFromBackground();
        }

        public void DispatchTouchEvent(MotionEvent e)
        {
            if (!disposed)
            {
                inputSource.OnTouchEvent(e);
            }
        }

        public bool DispatchGenericMotionEvent(MotionEvent e)
        {
            if (disposed)
            {
                return false;
            }

            return inputSource.OnGenericMotionEvent(e);
        }

        public bool DispatchKeyEvent(KeyEvent? e, bool pressed)
        {
            if (disposed || e == null)
            {
                return false;
            }

            if (inputSource.OnGamepadKeyEvent(e, pressed))
            {
                return true;
            }

            KeyCode key = inputSource.OnKeyEvent(e.KeyCode, pressed);
            if (pressed)
            {
                DispatchTextInputFromKeyEvent(e);
            }

            return key != KeyCode.Unknown;
        }

        internal void DispatchRejectedLineBreak(long sessionId, long connectionId)
        {
            if (disposed) return;
            PostOnGlThread(() =>
            {
                if (textInputHandler.IsCurrentInputConnection(sessionId, connectionId))
                    Application?.UI.GetFocusedTextInput()?.ReportRejectedLineBreak();
            });
        }

        internal void DispatchImeAction(long sessionId, long connectionId)
        {
            if (disposed) return;
            PostOnGlThread(() =>
            {
                if (textInputHandler.IsCurrentInputConnection(sessionId, connectionId))
                    textInputHandler.OnTextInput("\r");
            });
        }

        public void DispatchTextInput(string text)
        {
            if (disposed || string.IsNullOrEmpty(text))
            {
                return;
            }

            PostOnGlThread(() =>
            {
                textInputHandler.OnTextInput(text);
            });
        }

        public TextInputState DispatchImeSessionReplacement(long sessionId, long connectionId, string? text, int selectionAnchor, int selectionCaret)
        {
            TextInputState previousState = textInputHandler.GetTextInputState();
            TextInputState proposedState = new(text, selectionAnchor, selectionCaret, previousState.MaxLength, previousState.ControlRectangle, previousState.CaretRectangle);
            if (disposed)
            {
                return proposedState;
            }

            string replacementText = text ?? string.Empty;
            PostOnGlThread(() =>
            {
                bool restartInput = textInputHandler.ApplyTextInputUpdate(sessionId, connectionId, proposedState, () =>
                {
                    TextInputState currentState = textInputHandler.GetTextInputState();
                    string oldText = currentState.Text;
                    TextInputEdit edit;
                    if (oldText == replacementText)
                    {
                        edit = TextInputEdit.SetSelection(selectionAnchor, selectionCaret);
                    }
                    else
                    {
                        int commonPrefixLength = GetCommonPrefixLength(oldText, replacementText);
                        int commonSuffixLength = GetCommonSuffixLength(oldText, replacementText, commonPrefixLength);
                        string insertedText = replacementText.Substring(commonPrefixLength, replacementText.Length - commonPrefixLength - commonSuffixLength);
                        edit = TextInputEdit.ReplaceRange(commonPrefixLength, oldText.Length - commonSuffixLength, insertedText, selectionAnchor, selectionCaret);
                    }

                    return textInputHandler.ApplyTextEdit(edit);
                });
                if (restartInput)
                {
                    PostOnGlThread(() => textInputHandler.RestartInputConnection(sessionId, connectionId));
                }
            });
            return proposedState;
        }

        public void DispatchImeSessionComposition(string text, int selectionStart, int selectionLength)
        {
            if (!disposed)
            {
                PostOnGlThread(() => textInputHandler.OnTextComposition(text, selectionStart, selectionLength));
            }
        }

        internal void DispatchImeSessionComposition(long sessionId, long connectionId, string text, int selectionStart, int selectionLength, (int Start, int End)? replacementRange)
        {
            if (!disposed)
            {
                PostOnGlThread(() =>
                {
                    if (textInputHandler.IsCurrentInputConnection(sessionId, connectionId))
                    {
                        textInputHandler.OnTextComposition(text, selectionStart, selectionLength, replacementRange);
                    }
                });
            }
        }

        public void AttachTextInputView(View view)
        {
            cursorView = view ?? throw new ArgumentNullException(nameof(view));
            textInputHandler.AttachView(view);
        }

        private void SetCursor(CursorRequest request)
        {
            ReadOnlyMemory<byte> pngBytes = request.Png;
            int width = request.Width, height = request.Height;
            MouseCursorType cursorType = request.Type;
            if (disposed || cursorView == null || (!pngBytes.IsEmpty && (width <= 0 || height <= 0)))
            {
                return;
            }

            int hotSpotX = request.HotSpotX, hotSpotY = request.HotSpotY;
            (ReadOnlyMemory<byte> PngBytes, int Width, int Height, int HotSpotX, int HotSpotY) cacheKey = (pngBytes, width, height, hotSpotX, hotSpotY);
            View view = cursorView;
            _ = view.Post(() =>
            {
                if (disposed)
                {
                    return;
                }

                try
                {
                    if (pngBytes.IsEmpty)
                    {
                        PointerIconType type = cursorType switch
                        {
                            MouseCursorType.Link => PointerIconType.Hand,
                            MouseCursorType.Text => PointerIconType.Text,
                            _ => PointerIconType.Arrow
                        };
                        view.PointerIcon = PointerIcon.GetSystemIcon(view.Context, type);
                        return;
                    }

                    lock (cursorCacheLock)
                    {
                        if (!cursorCache.TryGetValue(cacheKey, out (Bitmap Bitmap, PointerIcon Icon) cachedCursor))
                        {
                            Bitmap bitmap = CreateCursorBitmap(pngBytes, width, height);
                            if (bitmap == null)
                            {
                                return;
                            }

                            PointerIcon icon = PointerIcon.Create(bitmap, hotSpotX, hotSpotY);
                            cachedCursor = (bitmap, icon);
                            cursorCache.Add(cacheKey, cachedCursor);
                        }

                        view.PointerIcon = cachedCursor.Icon;
                    }
                }
                catch (ObjectDisposedException)
                {
                    // 在Post排队时，View可能被销毁释放
                }
            });
        }

        public void InvokeOnGlThread(Action action) => loop.Invoke(action);

        public void PostOnGlThread(Action action) => loop.Post(action);

        public T InvokeOnGlThread<T>(Func<T> action) => loop.Invoke(action);

        public void InvokeOnRenderThread(Action action)
        {
            InvokeOnGlThread(action);
        }

        public T InvokeOnRenderThread<T>(Func<T> action)
        {
            return InvokeOnGlThread(action);
        }

        public void SetPreferredWindowSize(int width, int height)
        {
            clientBoundsChanged = true;
        }

        public void SetFullScreen(bool fullScreen)
        {
        }

        public void ToggleFullScreen()
        {
        }

        public bool RequestExit()
        {
            if (exitRequested)
            {
                return true;
            }

            exitRequested = true;
            Pause();
            Registry.Flush();
            activity.RequestExit();
            return true;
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
            cleanup.Run(() => DisposeCursor());
            cleanup.Run(() => Pause());
            cleanup.Dispose(Accessibility);
            cleanup.Run(() => runtime?.Dispose());
            cleanup.Dispose(loop);
            cleanup.Run(() => audio?.Dispose());
            cleanup.Run(() => DisposeGraphicsResources());
            cleanup.Run(() => AndroidLog.Info("WindEngine", "Android native surface disposed."));
            cleanup.ThrowIfFailed("Platform host cleanup failed.");
        }

        private void DetachSurfaceResources()
        {
            frameRateVote = 0;
            graphicsBackend?.DestroySurface();
            if (window != 0)
            {
                AndroidWindow.ANativeWindow_release((ANativeWindow*)window);
                window = 0;
            }
        }

        private void DisposeGraphicsResources()
        {
            DetachSurfaceResources();
            graphicsBackend?.Dispose();
            graphicsBackend = null;
        }

        private bool RequestGraphicsContextRecovery(Exception exception)
        {
            if (runtime is { IsDisposed: false }) runtime.SetActive(false);
            Registry.Flush();
            return activity.TryRestartAfterGraphicsContextLoss(exception);
        }

        private bool SetDrawableSize(int width, int height)
        {
            int newWidth = Math.Max(1, width);
            int newHeight = Math.Max(1, height);
            RenderDisplayOrientation newOrientation = GetInterfaceOrientation(newWidth, newHeight);
            if (newOrientation != interfaceOrientation)
            {
                interfaceOrientation = newOrientation;
            }

            if (newWidth == DrawableWidth && newHeight == DrawableHeight)
            {
                return false;
            }

            DrawableWidth = newWidth;
            DrawableHeight = newHeight;
            clientBoundsChanged = true;
            inputSource.SetTouchDisplaySize(newWidth, newHeight);
            return true;
        }

        private static RenderDisplayOrientation GetInterfaceOrientation(int width, int height)
        {
            return height > width ? RenderDisplayOrientation.Portrait : RenderDisplayOrientation.LandscapeLeft;
        }

        internal void SetLoopWakeCallback(Action wake) => loop.SetWakeCallback(wake);

        internal void PumpLoop()
        {
            if (disposed)
            {
                return;
            }

            if (graphicsBackend?.HasSurface == true)
            {
                graphicsBackend.MakeCurrent();
            }

            loop.Pump();
        }

        private void SetFrameRateHint(RenderRate rate)
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(30) || cursorView is not SurfaceView view) return;
            // Zero clears the vote. Choreographer remains the only source of frame timestamps.
            float target = IsActive && rate.Kind == RenderRateKind.Capped
                ? (float)Math.Max(runtime.Frames.FixedRate, rate.FramesPerSecond) : 0;
            try
            {
                if (view.Holder?.Surface is not { IsValid: true } surface) return;
                if (target > 0 && view.Display is { } display && display.GetMode() is { } current &&
                    display.GetSupportedModes() is { Length: > 0 } modes)
                {
                    // Never switch resolution. Display.RefreshRate may already be divided for this app.
                    Span<float> rates = modes.Length <= 32 ? stackalloc float[modes.Length] : new float[modes.Length];
                    int count = 0;
                    foreach (var mode in modes)
                        if (mode.PhysicalWidth == current.PhysicalWidth && mode.PhysicalHeight == current.PhysicalHeight)
                            rates[count++] = mode.RefreshRate;
                    target = AndroidFrameRate.Vote(target, rates[..count]);
                }
                if (target == frameRateVote) return;
                surface.SetFrameRate(target, (int)SurfaceFrameRateCompatibility.Default);
                frameRateVote = target;
                // The system may asynchronously change the rate reported to this app.
                nextDisplayCheck = Math.Min(nextDisplayCheck, stopwatch.ElapsedMilliseconds + 100);
            }
            catch (Java.Lang.IllegalStateException) { /* Surface destruction raced this optional hint. */ }
        }

        private bool UpdateAndDraw(long frameTimeNanos)
        {
            if (stopwatch.ElapsedMilliseconds >= nextDisplayCheck)
            {
                nextDisplayCheck = stopwatch.ElapsedMilliseconds + 500;
                float current = cursorView?.Display?.RefreshRate ?? 0;
                if (current != displayRate)
                {
                    displayRate = current;
                    runtime.Presentation.DisplayChanged();
                }
            }
            double totalSeconds = stopwatch.Elapsed.TotalSeconds;
            double elapsed = GetFrameElapsedSeconds(frameTimeNanos, totalSeconds);
            if (clientBoundsChanged)
            {
                runtime.Resize(DrawableWidth, DrawableHeight, options.Width, options.Height, safeAreaInsets);
                clientBoundsChanged = false;
            }

            return runtime.TickAfterPump(TimeSpan.FromSeconds(Math.Max(0, elapsed)));
        }

        private double GetFrameElapsedSeconds(long frameTimeNanos, double totalSeconds)
        {
            double elapsedSeconds = Math.Max(0.0, totalSeconds - lastFrameSeconds);
            lastFrameSeconds = totalSeconds;
            if (frameTimeNanos > 0)
            {
                if (lastFrameTimeNanos > 0 && frameTimeNanos >= lastFrameTimeNanos)
                {
                    elapsedSeconds = (frameTimeNanos - lastFrameTimeNanos) * NanosecondsToSeconds;
                }

                lastFrameTimeNanos = frameTimeNanos;
            }

            return Math.Max(0, elapsedSeconds);
        }

        private void ResetFrameTiming()
        {
            lastFrameSeconds = stopwatch.Elapsed.TotalSeconds;
            lastFrameTimeNanos = nextDisplayCheck = 0;
        }

        private static Bitmap CreateCursorBitmap(ReadOnlyMemory<byte> pngBytes, int cursorWidth, int cursorHeight)
        {
            byte[] bytes;
            int offset;
            int count;
            if (MemoryMarshal.TryGetArray(pngBytes, out ArraySegment<byte> segment))
            {
                bytes = segment.Array;
                offset = segment.Offset;
                count = segment.Count;
            }
            else
            {
                bytes = pngBytes.ToArray();
                offset = 0;
                count = bytes.Length;
            }

            Bitmap decoded = BitmapFactory.DecodeByteArray(bytes, offset, count);
            if (decoded == null)
            {
                return null;
            }

            if (decoded.Width == cursorWidth && decoded.Height == cursorHeight)
            {
                return decoded;
            }

            Bitmap scaled = Bitmap.CreateScaledBitmap(decoded, cursorWidth, cursorHeight, false);
            decoded.Dispose();
            return scaled;
        }

        private void DisposeCursor()
        {
            View view = cursorView;
            cursorView = null;
            if (view != null)
            {
                _ = view.Post(() => view.PointerIcon = null);
            }

            lock (cursorCacheLock)
            {
                foreach ((Bitmap Bitmap, PointerIcon Icon) cachedCursor in cursorCache.Values)
                {
                    cachedCursor.Icon.Dispose();
                    cachedCursor.Bitmap.Dispose();
                }

                cursorCache.Clear();
            }
        }

        private void ThrowIfDisposed()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(AndroidHost));
            }
        }

        private void DispatchTextInputFromKeyEvent(KeyEvent e)
        {
            if (IsShortcutModifierPressed(e))
            {
                return;
            }

            int unicodeChar = e.UnicodeChar;
            if (unicodeChar <= 0)
            {
                return;
            }

            string text = char.ConvertFromUtf32(unicodeChar);
            if (text.Length == 1 && char.IsControl(text[0]))
            {
                return;
            }

            DispatchTextInput(text);
        }

        private static bool IsShortcutModifierPressed(KeyEvent e)
        {
            MetaKeyStates metaState = e.MetaState;
            return (metaState & (MetaKeyStates.CtrlOn | MetaKeyStates.AltOn | MetaKeyStates.MetaOn)) != 0;
        }

        private static int GetCommonPrefixLength(string left, string right)
        {
            int maximumLength = Math.Min(left.Length, right.Length);
            int length = 0;
            while (length < maximumLength && left[length] == right[length])
            {
                length++;
            }

            return IsInsideSurrogatePair(left, length) || IsInsideSurrogatePair(right, length) ? length - 1 : length;
        }

        private static int GetCommonSuffixLength(string left, string right, int commonPrefixLength)
        {
            int maximumLength = Math.Min(left.Length, right.Length) - commonPrefixLength;
            int length = 0;
            while (length < maximumLength && left[left.Length - length - 1] == right[right.Length - length - 1])
            {
                length++;
            }

            return IsInsideSurrogatePair(left, left.Length - length) || IsInsideSurrogatePair(right, right.Length - length) ? length - 1 : length;
        }

        private static bool TouchesSurrogate(string text, int start, int length)
        {
            int end = start + length;
            if (IsInsideSurrogatePair(text, start) || IsInsideSurrogatePair(text, end))
            {
                return true;
            }

            for (int index = start; index < end; index++)
            {
                if (char.IsSurrogate(text[index]))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsInsideSurrogatePair(string text, int index)
        {
            return index > 0 && index < text.Length && char.IsHighSurrogate(text[index - 1]) && char.IsLowSurrogate(text[index]);
        }

    }
}
