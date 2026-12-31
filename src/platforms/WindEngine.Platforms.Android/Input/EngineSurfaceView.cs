using WindEngine.Input;
#nullable enable annotations
using global::Android.Content.PM;
using global::Android.Content;
using global::Android.Content.Res;
using global::Android.Hardware.Display;
using global::Android.OS;
using global::Android.Runtime;
using global::Android.Text;
using global::Android.Views;
using AccessibilityNodeProvider = global::Android.Views.Accessibility.AccessibilityNodeProvider;
using global::Android.Views.InputMethods;
using global::Android.Window;
using global::Android.Widget;
using Java.Lang;
using WindEngine;
using WindEngine.UI.Geometry;
using AndroidFormat = global::Android.Graphics.Format;
using Exception = System.Exception;
using Math = System.Math;

namespace WindEngine.Platforms.Android.Input
{
    internal sealed unsafe class EngineSurfaceView : SurfaceView, ISurfaceHolderCallback, Choreographer.IFrameCallback, DisplayManager.IDisplayListener
    {
        private readonly EngineActivity owner;
        private readonly Lock sync = new();
        private readonly HandlerThread renderThread;
        private readonly Handler renderHandler;
        private readonly AndroidAccessibilityProvider accessibility;
        private AndroidHost application;
        private bool disposed;
        private bool hostResumed;
        private bool windowFocused;
        private bool surfaceAvailable;
        private bool rendering;
        private UiThickness renderThreadSafeAreaInsets;
        private readonly int[] windowLocation = new int[2];
        private DisplayManager? displayManager;
        private SurfaceOrientation? insetRotation;
        private volatile int keyboardHeight;
        internal int KeyboardHeight => keyboardHeight;
        public EngineSurfaceView(EngineActivity context) : base(context)
        {
            owner = context;
            accessibility = new(this, () => GetApplication()?.Accessibility);
            ImportantForAccessibility = ImportantForAccessibility.Yes;
            renderThread = new HandlerThread("WindEngineRenderThread");
            renderThread.Start();
            renderHandler = new Handler(renderThread.Looper);
            Holder.AddCallback(this);
            Focusable = true;
            FocusableInTouchMode = true;
            RequestFocus();
        }

        public void SurfaceCreated(ISurfaceHolder holder)
        {
            ANativeWindow* window = AndroidWindow.ANativeWindow_fromSurface(JNIEnv.Handle, holder.Surface.Handle);
            if (window == null)
            {
                ReportFatalError("Android Surface Error", new InvalidOperationException("ANativeWindow_fromSurface returned null."));
                return;
            }

            int width = Math.Max(1, AndroidWindow.ANativeWindow_getWidth(window));
            int height = Math.Max(1, AndroidWindow.ANativeWindow_getHeight(window));
            if (!PostToRenderThread(() =>
            {
                try
                {
                    DetachApplicationOnRenderThread();
                    AndroidHost currentApplication = owner.GetOrCreateApplication((nint)window, width, height);
                    SetApplication(currentApplication);
                    currentApplication.SetLoopWakeCallback(() => renderHandler.Post(() =>
                    {
                        try
                        {
                            currentApplication.PumpLoop();
                        }
                        catch (Exception error)
                        {
                            StopRenderingOnRenderThread();
                            ReportFatalError("Application Loop Error", error);
                        }
                    }));
                    currentApplication.AttachTextInputView(this);
                    currentApplication.SetSafeAreaInsets(renderThreadSafeAreaInsets);
                    currentApplication.OnSurfaceCreated();
                    surfaceAvailable = true;
                    UpdateApplicationActivityOnRenderThread();
                    if (IsHostResumed())
                    {
                        StartRenderingOnRenderThread();
                    }
                }
                catch (Exception ex)
                {
                    surfaceAvailable = false;
                    StopRenderingOnRenderThread();
                    ReportFatalError("Android Surface Initialization Error", ex);
                }
            }))
            {
                AndroidWindow.ANativeWindow_release(window);
            }
        }

        // Read Android view geometry on the UI thread. Older releases may change the visible
        // display frame without dispatching IME insets or resizing the surface.
        private void UpdateKeyboardHeight(object sender, EventArgs args) =>
            keyboardHeight = AndroidNativeTextInputHandler.MeasureKeyboardHeight(this);

        protected override void OnAttachedToWindow()
        {
            base.OnAttachedToWindow();
            if (!OperatingSystem.IsAndroidVersionAtLeast(30)) ViewTreeObserver.GlobalLayout += UpdateKeyboardHeight;
            if (OperatingSystem.IsAndroidVersionAtLeast(31))
            {
                displayManager = owner.GetSystemService(Context.DisplayService) as DisplayManager;
                displayManager?.RegisterDisplayListener(this, Handler);
            }
        }

        protected override void OnDetachedFromWindow()
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(30)) ViewTreeObserver.GlobalLayout -= UpdateKeyboardHeight;
            displayManager?.UnregisterDisplayListener(this);
            displayManager = null;
            insetRotation = null;
            keyboardHeight = 0;
            base.OnDetachedFromWindow();
        }

        public void OnDisplayAdded(int displayId) { }
        public void OnDisplayRemoved(int displayId) { }

        public void OnDisplayChanged(int displayId)
        {
            // A half-turn can skip both layout and configuration changes.
            if (Display is { } display && display.DisplayId == displayId && display.Rotation != insetRotation)
                RequestApplyInsets();
        }

        public override WindowInsets OnApplyWindowInsets(WindowInsets insets)
        {
            keyboardHeight = AndroidNativeTextInputHandler.MeasureKeyboardHeight(this);
            PublishSafeArea(insets);
            return base.OnApplyWindowInsets(insets);
        }

        private static UiThickness ReadSystemInsets(WindowInsets insets)
        {
            UiThickness safeArea;
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                var safe = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout());
                safeArea = new(safe.Left, safe.Top, safe.Right, safe.Bottom);
            }
            else
            {
#pragma warning disable CA1422
                safeArea = AndroidSafeArea.LegacyBars(
                    new(insets.SystemWindowInsetLeft, insets.SystemWindowInsetTop, insets.SystemWindowInsetRight, insets.SystemWindowInsetBottom),
                    new(insets.StableInsetLeft, insets.StableInsetTop, insets.StableInsetRight, insets.StableInsetBottom));
#pragma warning restore CA1422
            }

            if (OperatingSystem.IsAndroidVersionAtLeast(28) && insets.DisplayCutout is { } cutout)
            {
                safeArea = AndroidSafeArea.Union(safeArea,
                    new(cutout.SafeInsetLeft, cutout.SafeInsetTop, cutout.SafeInsetRight, cutout.SafeInsetBottom));
                if (OperatingSystem.IsAndroidVersionAtLeast(30) && cutout.WaterfallInsets is { } waterfall)
                    safeArea = AndroidSafeArea.Union(safeArea, new(waterfall.Left, waterfall.Top, waterfall.Right, waterfall.Bottom));
            }
            return safeArea;
        }

        protected override void OnConfigurationChanged(Configuration newConfig)
        {
            base.OnConfigurationChanged(newConfig);
            // A move between displays can leave the view size unchanged.
            RequestApplyInsets();
        }

        protected override void OnLayout(bool changed, int left, int top, int right, int bottom)
        {
            base.OnLayout(changed, left, top, right, bottom);
            if (!changed) return;
            keyboardHeight = AndroidNativeTextInputHandler.MeasureKeyboardHeight(this);
            // The first inset dispatch can precede layout; refresh the window coordinates afterwards.
            PublishSafeArea();
        }

        private void PublishSafeArea(WindowInsets? dispatched = null)
        {
            // Ancestors can consume part of the dispatched insets. Use one window
            // coordinate space for both system obstructions and rounded corners.
            var rootInsets = RootWindowInsets;
            if ((rootInsets ?? dispatched) is not { } source) return;
            UiThickness safeArea = ReadSystemInsets(source);
            if (rootInsets != null && Width > 0 && Height > 0 && RootView is { Width: > 0, Height: > 0 } window)
            {
                GetLocationInWindow(windowLocation);
                UiRect surface = new(windowLocation[0], windowLocation[1], Width, Height);
                safeArea = AndroidSafeArea.ToSurface(safeArea, new(window.Width, window.Height), surface);
                if (OperatingSystem.IsAndroidVersionAtLeast(31) && Display is { } display && display.GetMode() is { } mode)
                {
                    insetRotation = display.Rotation;
                    safeArea = AndroidSafeArea.IncludeRoundedCorners(safeArea, surface,
                        new(mode.PhysicalWidth, mode.PhysicalHeight), (int)insetRotation.Value,
                        ReadCorner(rootInsets, RoundedCornerPosition.TopLeft),
                        ReadCorner(rootInsets, RoundedCornerPosition.TopRight),
                        ReadCorner(rootInsets, RoundedCornerPosition.BottomRight),
                        ReadCorner(rootInsets, RoundedCornerPosition.BottomLeft));
                }
            }

            PostToRenderThread(() =>
            {
                renderThreadSafeAreaInsets = safeArea;
                GetApplication()?.SetSafeAreaInsets(safeArea);
            });
        }

        [System.Runtime.Versioning.SupportedOSPlatform("android31.0")]
        private static AndroidSafeArea.Corner ReadCorner(WindowInsets insets, RoundedCornerPosition position)
        {
            using RoundedCorner corner = insets.GetRoundedCorner((int)position);
            if (corner == null || corner.Radius <= 0) return default;
            using var center = corner.Center;
            return new AndroidSafeArea.Corner(center.X, center.Y, corner.Radius);
        }

        public void SurfaceChanged(ISurfaceHolder holder, AndroidFormat format, int width, int height)
        {
            DispatchSurfaceSizeChanged(width, height);
        }

        public void SurfaceDestroyed(ISurfaceHolder holder)
        {
            Exception cleanupException = null;
            using ManualResetEventSlim cleanupCompleted = new(false);
            if (!PostToRenderThread(() =>
            {
                try
                {
                    surfaceAvailable = false;
                    StopRenderingOnRenderThread();
                    DetachApplicationOnRenderThread();
                }
                catch (Exception ex)
                {
                    cleanupException = ex;
                }
                finally
                {
                    cleanupCompleted.Set();
                }
            }))
            {
                return;
            }

            // Android may destroy the underlying Surface as soon as this callback returns.
            // Wait until the render thread has stopped using it and released its EGLSurface.
            cleanupCompleted.Wait();
            if (cleanupException != null)
            {
                EntryModule.LogException(nameof(SurfaceDestroyed), cleanupException);
                ReportFatalError("Android Surface Cleanup Error", cleanupException);
            }
        }

        public void DoFrame(long frameTimeNanos)
        {
            if (!rendering)
            {
                return;
            }

            Choreographer.Instance.PostFrameCallback(this);
            AndroidHost currentApplication = GetApplication();
            try
            {
                currentApplication?.OnSurfaceRendered(frameTimeNanos);
                if (currentApplication?.Accessibility is { } host && accessibility.IsEnabled &&
                    host.Update(currentApplication.DrawableWidth, currentApplication.DrawableHeight, true, currentApplication.IsActive))
                    accessibility.NotifyChanged();
            }
            catch (Exception ex)
            {
                EntryModule.LogException(nameof(DoFrame), ex);
                StopRenderingOnRenderThread();
                ReportFatalError("Android Rendering Error", ex);
                return;
            }

            if (currentApplication?.GraphicsRecoveryRequested == true || currentApplication?.HasSurface == false)
            {
                StopRenderingOnRenderThread();
                return;
            }

            if (currentApplication?.ExitRequested == true)
            {
                StopRenderingOnRenderThread();
                return;
            }
        }

        public void ResumeRendering()
        {
            lock (sync)
            {
                if (disposed)
                {
                    return;
                }

                hostResumed = true;
            }

            PostToRenderThread(() =>
            {
                if (!IsHostResumed())
                {
                    return;
                }

                UpdateApplicationActivityOnRenderThread();
                StartRenderingOnRenderThread();
            });
        }

        public void PauseRendering()
        {
            lock (sync)
            {
                if (disposed)
                {
                    return;
                }

                hostResumed = false;
            }

            PostToRenderThread(() =>
            {
                GetApplication()?.Pause();
                StopRenderingOnRenderThread();
            });
        }

        public void SetWindowFocused(bool focused)
        {
            lock (sync)
            {
                if (disposed)
                {
                    return;
                }

                windowFocused = focused;
            }

            PostToRenderThread(UpdateApplicationActivityOnRenderThread);
        }

        public void DisposeApplication(bool destroySharedApplication)
        {
            lock (sync)
            {
                if (disposed)
                {
                    return;
                }

                disposed = true;
                hostResumed = false;
                windowFocused = false;
            }

            _ = renderHandler.Post(() =>
            {
                surfaceAvailable = false;
                StopRenderingOnRenderThread();
                DetachApplicationOnRenderThread();
                if (destroySharedApplication)
                {
                    owner.DestroyHostedApplication();
                }

                _ = renderThread.QuitSafely();
            });
        }

        public override bool OnTouchEvent(MotionEvent e)
        {
            GetApplication()?.DispatchTouchEvent(e);
            return true;
        }

        public override bool OnGenericMotionEvent(MotionEvent e)
        {
            bool handled = GetApplication()?.DispatchGenericMotionEvent(e) == true;
            return handled || base.OnGenericMotionEvent(e);
        }

        public void DispatchBackButton()
        {
            PostToRenderThread(() =>
            {
                using KeyEvent down = new(KeyEventActions.Down, Keycode.Escape);
                using KeyEvent up = new(KeyEventActions.Up, Keycode.Escape);
                GetApplication()?.DispatchKeyEvent(down, true);
                GetApplication()?.DispatchKeyEvent(up, false);
            });
        }

        public override bool OnKeyDown(Keycode keyCode, KeyEvent e)
        {
            bool handled = GetApplication()?.DispatchKeyEvent(e, true) == true;
            return handled || base.OnKeyDown(keyCode, e);
        }

        public override bool OnKeyUp(Keycode keyCode, KeyEvent e)
        {
            bool handled = GetApplication()?.DispatchKeyEvent(e, false) == true;
            return handled || base.OnKeyUp(keyCode, e);
        }

        public override bool OnCheckIsTextEditor()
        {
            return GetApplication()?.TextInputHandler.Enabled == true;
        }

        public override IInputConnection OnCreateInputConnection(EditorInfo outAttrs)
        {
            if (!OnCheckIsTextEditor())
            {
                return null;
            }

            AndroidNativeTextInputHandler textInputHandler = GetApplication()?.TextInputHandler;
            long sessionId = 0;
            long connectionId = 0;
            TextInputState context = textInputHandler == null ? TextInputState.CreateEmpty() : textInputHandler.BeginInputConnection(out sessionId, out connectionId);
            var options = context.Options;
            outAttrs.InputType = GetInputType(context);
            var action = options.ReturnKeyType switch
            {
                TextReturnKeyType.Search => ImeAction.Search,
                TextReturnKeyType.Send => ImeAction.Send,
                TextReturnKeyType.Go => ImeAction.Go,
                TextReturnKeyType.Next => ImeAction.Next,
                TextReturnKeyType.Done => ImeAction.Done,
                TextReturnKeyType.Return => ImeAction.None,
                _ => context.Multiline && !options.SubmitOnEnter ? ImeAction.None : ImeAction.Done
            };
            outAttrs.ImeOptions = ImeFlags.NoExtractUi | ImeFlags.NoFullscreen | (ImeFlags)action;
            if (context.IsSecure && OperatingSystem.IsAndroidVersionAtLeast(26))
                outAttrs.ImeOptions |= ImeFlags.NoPersonalizedLearning;
            outAttrs.InitialSelStart = context.SelectionAnchor;
            outAttrs.InitialSelEnd = context.SelectionCaret;
            if (!context.IsSecure && OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                outAttrs.SetInitialSurroundingText(context.Text);
            }

            return new EngineInputConnection(this, context, sessionId, connectionId);
        }

        internal static InputTypes GetInputType(TextInputState state)
        {
            var options = state.Options;
            if (state.IsSecure)
                return options.KeyboardType == TextKeyboardType.Number
                    ? InputTypes.ClassNumber | InputTypes.NumberVariationPassword
                    : InputTypes.ClassText | InputTypes.TextVariationPassword | InputTypes.TextFlagNoSuggestions;

            switch (options.KeyboardType)
            {
                case TextKeyboardType.Number: return InputTypes.ClassNumber | InputTypes.NumberFlagSigned;
                case TextKeyboardType.Decimal: return InputTypes.ClassNumber | InputTypes.NumberFlagDecimal | InputTypes.NumberFlagSigned;
                case TextKeyboardType.Phone: return InputTypes.ClassPhone;
            }

            var type = InputTypes.ClassText;
            if (options.KeyboardType == TextKeyboardType.Email) type |= InputTypes.TextVariationEmailAddress;
            if (options.KeyboardType == TextKeyboardType.Url) type |= InputTypes.TextVariationUri;
            if (state.Multiline && !options.SubmitOnEnter) type |= InputTypes.TextFlagMultiLine;
            if (options.AutoCapitalize == true) type |= InputTypes.TextFlagCapSentences;
            if (options.Suggestions == false) type |= InputTypes.TextFlagNoSuggestions;
            else if (options.AutoCorrect == true) type |= InputTypes.TextFlagAutoCorrect;
            return type;
        }

        internal void DispatchImeAction(long sessionId, long connectionId) =>
            GetApplication()?.DispatchImeAction(sessionId, connectionId);

        internal void DispatchRejectedLineBreak(long sessionId, long connectionId) =>
            GetApplication()?.DispatchRejectedLineBreak(sessionId, connectionId);

        private void StartRenderingOnRenderThread()
        {
            if (rendering || !surfaceAvailable || application == null)
            {
                return;
            }

            rendering = true;
            Choreographer.Instance.PostFrameCallback(this);
        }

        private void StopRenderingOnRenderThread()
        {
            if (!rendering)
            {
                return;
            }

            rendering = false;
            Choreographer.Instance.RemoveFrameCallback(this);
        }

        private void DetachApplicationOnRenderThread()
        {
            AndroidHost currentApplication = GetApplication();
            if (currentApplication == null)
            {
                return;
            }

            SetApplication(null);
            accessibility.NotifyChanged();
            currentApplication.OnSurfaceDestroyed();
        }

        public override AccessibilityNodeProvider AccessibilityNodeProvider => accessibility;

        protected override bool DispatchHoverEvent(MotionEvent? e) =>
            (e != null && accessibility.HandleHover(e)) || base.DispatchHoverEvent(e);

        private void DispatchTextInput(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            GetApplication()?.DispatchTextInput(text);
        }

        internal bool IsCurrentInputConnection(long sessionId, long connectionId)
        {
            return GetApplication()?.TextInputHandler.IsCurrentInputConnection(sessionId, connectionId) == true;
        }

        internal string GetImeClipboardText(long sessionId, long connectionId)
        {
            var handler = GetApplication()?.TextInputHandler;
            return handler?.IsCurrentInputConnection(sessionId, connectionId) == true ? handler.GetClipboardText() : string.Empty;
        }

        internal void DispatchImeSessionReplacement(long sessionId, long connectionId, string text, int selectionStart, int selectionEnd)
        {
            GetApplication()?.DispatchImeSessionReplacement(sessionId, connectionId, text, selectionStart, selectionEnd);
        }

        internal void DispatchImeSessionComposition(long sessionId, long connectionId, string text, int selectionStart, int selectionLength, (int Start, int End)? replacementRange)
        {
            GetApplication()?.DispatchImeSessionComposition(sessionId, connectionId, text, selectionStart, selectionLength, replacementRange);
        }

        private void DispatchSurfaceSizeChanged(int width, int height)
        {
            int drawableWidth = Math.Max(1, width);
            int drawableHeight = Math.Max(1, height);
            PostToRenderThread(() => GetApplication()?.OnSurfaceChanged(drawableWidth, drawableHeight));
        }

        private AndroidHost GetApplication()
        {
            lock (sync)
            {
                return application;
            }
        }

        private void SetApplication(AndroidHost value)
        {
            lock (sync)
            {
                application = value;
            }
        }

        private bool IsHostResumed()
        {
            lock (sync)
            {
                return hostResumed && !disposed;
            }
        }

        private bool ShouldApplicationBeActive()
        {
            lock (sync)
            {
                return hostResumed && windowFocused && !disposed;
            }
        }

        private void UpdateApplicationActivityOnRenderThread()
        {
            AndroidHost currentApplication = GetApplication();
            if (ShouldApplicationBeActive())
            {
                currentApplication?.Resume();
            }
            else
            {
                currentApplication?.Pause();
            }
        }

        private void ReportFatalError(string title, Exception exception)
        {
            EngineActivity activity = owner;
            if (activity != null)
            {
                _ = activity.ShowFatalError(title, exception);
            }
            else
            {
                AndroidLog.Error("WindEngine", $"{title}: {exception}");
            }
        }

        private bool PostToRenderThread(Action action)
        {
            lock (sync)
            {
                if (disposed)
                {
                    return false;
                }
            }

            return renderHandler.Post(action);
        }
    }
}
