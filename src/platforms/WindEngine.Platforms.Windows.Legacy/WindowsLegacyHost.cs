using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using WindEngine.App;
using WindEngine.App.Storage;
using GameApplication = WindEngine.App.Application;
using WindEngine.Graphics.Direct3D8;
using WindEngine.Graphics.Direct3D10;
using WindEngine.Graphics.Direct3D9;
using WindEngine.Graphics.OpenGL;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Input;

namespace WindEngine.Platforms.Windows.Legacy
{
    /// <summary>Single-window WinForms host. All callbacks run on its STA render thread.</summary>
    public sealed class WindowsLegacyHost : Form, IGraphicsDriverHost
    {
        private readonly int threadId = Thread.CurrentThread.ManagedThreadId;
        private readonly WindowInput input = new();
        private readonly WindowTextInput textInput = new();
        private readonly WindowCursor cursors = new();
        private readonly System.Windows.Forms.Timer timer = new() { Interval = 1 };
        private readonly Stopwatch clock = new();
        private readonly Icon executableIcon;
        private readonly FrameScheduler scheduler;
        private readonly int logicalWidth, logicalHeight;
        private Func<AppHostServices, GameApplication> factory;
        private GameStorage storage;
        private GameApplication app;
        private WaveOutAudio audio;
        private bool enableAudio;
        private bool active = true;
        private readonly GraphicsBackend backend;
        private IGraphicsDriver driver;
        internal string D3D10FeatureLevel { get; set; }
        internal bool UseOriginalD3D10 { get; set; }
        internal bool UseFixedFunctionOpenGL { get; set; }
        private WglContext wgl;
        private Action resizeDriver, presentDriver;
        private TimeSpan last;
        private MouseButtons buttons;
        private Rectangle windowedBounds;
        private FormWindowState windowedState;
        private FormBorderStyle windowedBorder;
        private Exception failure;
        private bool resizing, sizeChanged, inFrame, exiting, started;

        public WindowsLegacyHost(string title, int width, int height, int updatesPerSecond = 60, bool verticalSync = true)
            : this(title, width, height, GraphicsBackend.Direct3D9, updatesPerSecond, verticalSync) { }

        public WindowsLegacyHost(string title, int width, int height, GraphicsBackend backend,
            int updatesPerSecond = 60, bool verticalSync = true)
        {
            if (backend is not (GraphicsBackend.Direct3D10 or GraphicsBackend.Direct3D9 or GraphicsBackend.Direct3D8 or GraphicsBackend.OpenGL or GraphicsBackend.Auto))
                throw new NotSupportedException("Windows.Legacy supports Direct3D10, Direct3D9, Direct3D8 and OpenGL.");
            if (backend == GraphicsBackend.Direct3D8 && IntPtr.Size != 4)
                throw new PlatformNotSupportedException("Direct3D 8 requires an x86 process.");
            this.backend = backend;
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
            Text = title;
            // Use the executable's icon (including WindPack's multi-size ICO) by default.
            // A caller can still set Form.Icon and retains ownership of that replacement.
            string executable = System.Windows.Forms.Application.ExecutablePath;
            if (!executable.StartsWith(@"\\", StringComparison.Ordinal))
            {
                executableIcon = System.Drawing.Icon.ExtractAssociatedIcon(executable);
                if (executableIcon != null) Icon = executableIcon;
            }
            logicalWidth = width;
            logicalHeight = height;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(width, height);
            KeyPreview = true;
            VerticalSync = verticalSync;
            scheduler = new FrameScheduler(updatesPerSecond);
            SetStyle(ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint, true);
            timer.Tick += Tick;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var settings = base.CreateParams;
                // WGL keeps the same DC and pixel format for the lifetime of the window.
                if (backend is GraphicsBackend.OpenGL or GraphicsBackend.Auto) settings.ClassStyle |= 0x20; // CS_OWNDC
                return settings;
            }
        }

        public event Action? Initialize;
        public event Action<TimeSpan>? UpdateFrame;
        public event Action<DrawingContext>? DrawFrame;
        public event Action? Shutdown;
        /// <summary>Runs after drawing, before the back buffer is presented.</summary>
        public event Action? BeforePresent;

        public RenderContext? Context { get; private set; }
        public IInputSource? Input => input;
        public double Interpolation => (app?.Frames ?? scheduler).Interpolation;
        public long PresentedFrames { get; private set; }
        public IntPtr WindowHandle => Handle;
        public int BackBufferWidth => ClientSize.Width;
        public int BackBufferHeight => ClientSize.Height;
        public int DisplayWidth => Screen.FromControl(this).Bounds.Width;
        public int DisplayHeight => Screen.FromControl(this).Bounds.Height;
        public bool CanToggleFullScreen => true;
        public bool IsFullScreen { get; private set; }
        public bool VerticalSync { get; }
        public bool IsRenderThread => Thread.CurrentThread.ManagedThreadId == threadId;

        public void InvokeOnRenderThread(Action action)
        {
            if (IsRenderThread) action();
            else Invoke(action);
        }

        public T InvokeOnRenderThread<T>(Func<T> action) => IsRenderThread ? action() : (T)Invoke(action);

        public void SetPreferredWindowSize(int width, int height)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
            if (!IsFullScreen) ClientSize = new Size(width, height);
        }

        public void ToggleFullScreen() => SetFullScreen(!IsFullScreen);

        public void SetFullScreen(bool fullScreen)
        {
            if (fullScreen == IsFullScreen) return;
            IsFullScreen = fullScreen;
            if (fullScreen)
            {
                var monitor = Screen.FromControl(this).Bounds;
                windowedState = WindowState;
                windowedBorder = FormBorderStyle;
                windowedBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                WindowState = FormWindowState.Normal;
                FormBorderStyle = FormBorderStyle.None;
                Bounds = monitor;
            }
            else
            {
                FormBorderStyle = windowedBorder;
                Bounds = windowedBounds;
                WindowState = windowedState;
            }
        }

        public void Run() => RunWindow(null, null, false);

        /// <summary>Run an engine application. Its own scheduler and render context own the frame.</summary>
        public void Run(Func<AppHostServices, GameApplication> createApp, GameStorage gameStorage, bool enableAudio = true)
        {
            if (createApp == null) throw new ArgumentNullException(nameof(createApp));
            if (gameStorage == null) throw new ArgumentNullException(nameof(gameStorage));
            if (UpdateFrame != null || DrawFrame != null)
                throw new InvalidOperationException("An application supplies its own update and draw callbacks.");
            RunWindow(createApp, gameStorage, enableAudio);
        }

        private void RunWindow(Func<AppHostServices, GameApplication> createApp, GameStorage gameStorage, bool enableAudio)
        {
            if (!IsRenderThread || Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
                throw new InvalidOperationException("Create and run the host on the same STA thread.");
            if (started || IsDisposed) throw new InvalidOperationException("Create a new host for each run.");
            started = true;
            factory = createApp;
            storage = gameStorage;
            this.enableAudio = enableAudio;
            try { System.Windows.Forms.Application.Run(this); }
            finally { ReleaseGraphics(); }
            if (failure != null) throw new InvalidOperationException("Windows.Legacy callback failed.", failure);
        }

        /// <summary>Request a normal close after the current callback returns.</summary>
        public void Exit()
        {
            if (exiting || IsDisposed) return;
            exiting = true;
            if (!inFrame) BeginInvoke(new Action(Close));
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (IsDisposed || exiting) return;
            inFrame = true;
            try
            {
                driver = CreateDriver();
                sizeChanged = false;
                if (factory == null) Context = new RenderContext(driver);
                else
                {
                    if (enableAudio) audio = new WaveOutAudio();
                    var services = new AppHostServices(driver, input, new UserDataRegistry(storage.UserData), SetCursor)
                    {
                        Presentation = PresentationHost.Desktop(new FramePacingOptions(0, 15, VerticalSync),
                            wgl != null ? wgl.Configure : null, ReadRefreshRate),
                        TextInput = textInput,
                        Audio = audio,
                        Storage = storage,
                        Interaction = WindowInteraction.Create(this),
                        SystemLanguageProvider = () => Thread.CurrentThread.CurrentUICulture.Name
                    };
                    app = AppHostServices.Create(factory, services);
                    Context = app.Render;
                    app.Resize(BackBufferWidth, BackBufferHeight, logicalWidth, logicalHeight);
                    if (!app.IsDisposed && !app.ExitRequested) app.Initialize();
                    if (app.IsDisposed || app.ExitRequested) { Exit(); return; }
                }
                Initialize?.Invoke();
                clock.Start();
                if (!IsDisposed) timer.Start();
            }
            catch (Exception error) { Fail(error); }
            finally { FinishFrame(); }
        }

        internal static IEnumerable<GraphicsBackend> AutoBackends()
        {
            yield return GraphicsBackend.Direct3D10;
            yield return GraphicsBackend.Direct3D9;
            yield return GraphicsBackend.OpenGL;
            if (IntPtr.Size == 4) yield return GraphicsBackend.Direct3D8;
        }

        private IGraphicsDriver CreateDriver()
        {
            if (backend != GraphicsBackend.Auto) return CreateDriver(backend);

            string failures = "";
            Exception lastError = null;
            foreach (var candidate in AutoBackends())
            {
                try { return CreateDriver(candidate); }
                catch (Exception error) when (GraphicsBackendSelection.IsUnavailable(error))
                {
                    failures += candidate + ": " + error.Message + Environment.NewLine;
                    lastError = error;
                }
            }
            throw new InvalidOperationException("No graphics backend could start. " + failures, lastError);
        }

        private IGraphicsDriver CreateDriver(GraphicsBackend selected)
        {
            if (selected == GraphicsBackend.Direct3D10)
            {
                var d10 = new D3D10GraphicsDriver(this, false, D3D10FeatureLevel, UseOriginalD3D10);
                resizeDriver = d10.OnClientSizeChanged;
                presentDriver = d10.Present;
                return d10;
            }
            if (selected == GraphicsBackend.Direct3D9)
            {
                var d9 = new D3D9GraphicsDriver(this);
                resizeDriver = d9.OnClientSizeChanged;
                presentDriver = d9.Present;
                return d9;
            }
            if (selected == GraphicsBackend.Direct3D8)
            {
                var d8 = new D3D8GraphicsDriver(this);
                resizeDriver = d8.OnClientSizeChanged;
                presentDriver = d8.Present;
                return d8;
            }

            var context = WglContext.Create(WindowHandle, UseFixedFunctionOpenGL);
            try
            {
                context.SetVerticalSync(VerticalSync);
                var gl = new OpenGLGraphicsDriver(this, context.Gl);
                resizeDriver = () => gl.OnDrawableSizeChanged();
                presentDriver = context.SwapBuffers;
                wgl = context;
                return gl;
            }
            catch { context.Dispose(); throw; }
        }

        private void SetCursor(CursorRequest request)
        {
            InvokeOnRenderThread(() => cursors.Apply(this, request));
        }

        private void FinishFrame()
        {
            inFrame = false;
            if (exiting && !IsDisposed) BeginInvoke(new Action(Close));
        }

        private void Fail(Exception error)
        {
            failure = error;
            timer.Stop();
            Exit();
        }

        private void Tick(object sender, EventArgs e)
        {
            if (exiting || inFrame || IsDisposed) return;
            inFrame = true;
            try
            {
                wgl?.MakeCurrent();
                var now = clock.Elapsed;
                audio?.CheckOutput();
                var elapsed = now - last;
                last = now;
                if (app != null)
                {
                    if (app.IsDisposed || app.ExitRequested) { Exit(); return; }
                    app.SetActive(active && WindowState != FormWindowState.Minimized);
                    if (app.IsDisposed || app.ExitRequested) { Exit(); return; }
                }
                if (resizing || WindowState == FormWindowState.Minimized || ClientSize.Width < 1 || ClientSize.Height < 1)
                {
                    scheduler.Reset();
                    return;
                }
                if (driver is D3D9GraphicsDriver d9 && !d9.TryRecoverDevice())
                {
                    scheduler.Reset();
                    return;
                }
                if (app == null) scheduler.Advance(elapsed, Update);
                if (exiting || IsDisposed) return;
                if (sizeChanged)
                {
                    sizeChanged = false;
                    resizeDriver();
                    app?.Resize(BackBufferWidth, BackBufferHeight, logicalWidth, logicalHeight);
                }
                if (app != null)
                {
                    if (app.IsDisposed || app.ExitRequested) { Exit(); return; }
                    bool drawn = app.Tick(elapsed);
                    if (app.IsDisposed || app.ExitRequested) Exit();
                    if (!drawn || app.IsDisposed) return;
                }
                else
                {
                    var screen = Context.BorrowGraphics();
                    try
                    {
                        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
                        try { DrawFrame?.Invoke(screen.Graphics); }
                        finally { driver.EndFrame(); }
                    }
                    finally { screen.Dispose(); }
                }
                // OpenGL queues batches until Present. Submit them before back-buffer readers run.
                if (driver is OpenGLGraphicsDriver gl) gl.Present();
                BeforePresent?.Invoke();
                if (IsDisposed || app?.IsDisposed == true) return;
                long start = Stopwatch.GetTimestamp();
                presentDriver();
                app?.Presentation.Submitted(start);
                PresentedFrames++;
            }
            catch (Exception error) when (driver is D3D9GraphicsDriver d9 && d9.HandleDeviceLoss(error)) { }
            catch (Exception error) { Fail(error); }
            finally { FinishFrame(); }
        }

        private void Update(TimeSpan step)
        {
            if (exiting) return;
            UpdateFrame?.Invoke(step);
            input.DiscardPendingInput();
        }

        protected override void OnClientSizeChanged(EventArgs e)
        {
            base.OnClientSizeChanged(e);
            sizeChanged = true;
        }

        protected override void OnResizeBegin(EventArgs e)
        {
            resizing = true;
            base.OnResizeBegin(e);
        }

        protected override void OnResizeEnd(EventArgs e)
        {
            base.OnResizeEnd(e);
            resizing = false;
            last = clock.Elapsed;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            input.Touchscreen.Attach(Handle);
            textInput.Attach(Handle);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            input.Touchscreen.Detach();
            textInput.Attach(IntPtr.Zero);
            base.OnHandleDestroyed(e);
        }

        private string pacingOutput;
        private double ReadRefreshRate()
        {
            pacingOutput = Screen.FromControl(this).DeviceName;
            IntPtr dc = CreateDC("DISPLAY", pacingOutput, null, IntPtr.Zero);
            if (dc == IntPtr.Zero) return 0;
            try { return GetDeviceCaps(dc, 116 /* VREFRESH */) is int hz and > 1 ? hz : 0; }
            finally { DeleteDC(dc); }
        }

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateDC(string driver, string device, string output, IntPtr init);
        [DllImport("gdi32.dll")] private static extern int GetDeviceCaps(IntPtr dc, int index);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x7e || (message.Msg == 3 && app != null && Screen.FromControl(this).DeviceName != pacingOutput))
                app?.Presentation.DisplayChanged(); // WM_DISPLAYCHANGE, WM_MOVE
            if (message.Msg == 0x1f) input.Touchscreen.Cancel(); // WM_CANCELMODE
            if (input.Touchscreen.Handle(this, ref message, active)) return;
            if (message.Msg is 0x10d or 0x10e or 0x10f or 0x281 or 0x286)
            {
                try
                {
                    if (message.Msg != 0x281) app?.Input.FlushPendingEvents();
                    if (textInput.HandleIme(ref message)) return;
                }
                catch (Exception error) { Fail(error); return; }
            }
            base.WndProc(ref message);
        }

        protected override bool IsInputKey(Keys keyData) => true;
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (e.Handled) return;
            try
            {
                app?.Input.FlushPendingEvents();
                if (!textInput.Enabled) return;
                textInput.Commit(e.KeyChar);
                e.Handled = true;
            }
            catch (Exception error) { Fail(error); }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (!textInput.IsComposing) input.Key(e.KeyCode, true);
            base.OnKeyDown(e);
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            input.Key(e.KeyCode, false);
            base.OnKeyUp(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            buttons |= e.Button;
            input.Pointer(e, buttons);
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            buttons &= ~e.Button;
            input.Pointer(e, buttons);
            base.OnMouseUp(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            input.Pointer(e, buttons);
            base.OnMouseMove(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            input.Pointer(e, buttons);
            base.OnMouseWheel(e);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture && buttons != MouseButtons.None)
            {
                buttons = MouseButtons.None;
                input.Reset(false);
            }
            base.OnMouseCaptureChanged(e);
        }

        protected override void OnActivated(EventArgs e)
        {
            active = true;
            input.Pads.SetActive(true);
            base.OnActivated(e);
        }

        protected override void OnDeactivate(EventArgs e)
        {
            active = false;
            input.Pads.SetActive(false);
            buttons = MouseButtons.None;
            input.Reset(true);
            textInput.Reset();
            base.OnDeactivate(e);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // A callback may pump messages. Let the driver finish the frame before
            // invoking closing handlers or releasing the swap chain.
            if (inFrame) { e.Cancel = true; Exit(); return; }
            base.OnFormClosing(e);
            if (e.Cancel && failure == null && app?.ExitRequested != true) { exiting = false; return; }
            e.Cancel = false;
            exiting = true;
            timer.Stop();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            ReleaseGraphics();
            base.OnFormClosed(e);
        }

        private void ReleaseGraphics()
        {
            if (driver == null) return;
            timer.Stop();
            try
            {
                var cleanup = new DisposalBatch();
                if (wgl != null) cleanup.Run(wgl.MakeCurrent);
                if (Context != null && Shutdown != null) cleanup.Run(Shutdown);
                if (app != null) cleanup.Dispose(app);
                else if (Context != null) cleanup.Dispose(Context);
                else cleanup.Dispose(driver);
                cleanup.Dispose(wgl);
                cleanup.Dispose(audio);
                cleanup.ThrowIfFailed();
            }
            catch (Exception error) { failure ??= error; }
            finally
            {
                Context = null;
                app = null;
                driver = null;
                resizeDriver = presentDriver = null;
                wgl = null;
                factory = null;
                storage = null;
                audio = null;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ReleaseGraphics();
                input.Pads.Dispose();
                timer.Dispose();
            }
            try { base.Dispose(disposing); }
            finally
            {
                if (disposing)
                {
                    cursors.Dispose();
                    executableIcon?.Dispose();
                }
            }
        }
    }
}
