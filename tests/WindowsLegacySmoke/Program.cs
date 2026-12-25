using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using WindEngine.App;
using WindEngine.Assets;
using WindEngine.Assets.Storage;
using WindEngine.Resources;
using WindEngine.Resources.Loaders;
using WindEngine.App.Storage;
using WindEngine.Graphics.Direct3D8;
using WindEngine.Graphics.Direct3D10;
using WindEngine.Graphics.Direct3D9;
using WindEngine.Graphics.OpenGL;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Input;
using WindEngine.Platforms.Windows;
using WindEngine.Platforms.Windows.Legacy;

internal static class Program
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr key, IntPtr flags);

    private static void Check(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }

    // Produce a small PNG independently of the engine decoder.
    private static void Decode()
    {
        using var image = new System.Drawing.Bitmap(3, 2);
        using var data = new MemoryStream();
        image.SetPixel(2, 1, System.Drawing.Color.FromArgb(255, 36, 50, 81));
        image.Save(data, System.Drawing.Imaging.ImageFormat.Png);
        Check(ImagePixels.TryDecode(data.ToArray(), out int w, out int h, out var pixels, out string error), error);
        Check(w == 3 && h == 2 && pixels[5] == unchecked((int)0xff243251), "PNG readback");
    }

    private static void TestFileTransfer()
    {
        string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "保存-" + Guid.NewGuid() + ".bin");
        try
        {
            using var source = new MemoryStream(new byte[] { 99, 7, 8, 9 });
            source.Position = 1;
            Check(!WindowInteraction.Save(null, source).Result && WindowInteraction.Pick(null).Result == null &&
                source.Position == 1, "File dialog cancellation");
            File.WriteAllText(path, "replace this file");
            Check(WindowInteraction.Save(path, source).Result && source.CanRead, "Save file and keep source open");
            var picked = WindowInteraction.Pick(path).Result;
            using var contents = picked.Content;
            Check(picked.Name == Path.GetFileName(path) && contents.Length == 3 && contents.ReadByte() == 7,
                "Picked file name, position and content");
            Console.WriteLine("PASS file transfer, overwrite and cancellation without interactive dialogs");
        }
        finally { File.Delete(path); }
    }

    private static void TestGamepads()
    {
        using var native = new XInputPads();
        native.Poll();
        Console.WriteLine("XInput library loaded: {0}", native.Available);
        bool attached = true;
        var sample = new XInputPads.State { Buttons = 0x1c00, LX = short.MinValue, RY = short.MaxValue, RT = 255 };
        uint Read(int slot, out XInputPads.State state)
        {
            state = sample;
            return attached && slot == 2 ? 0u : 1167u;
        }
        using var stopped = new ManualResetEvent(false);
        XInputPads.Motors last = default;
        uint Write(int slot, ref XInputPads.Motors motors)
        {
            if (slot != 2) return 1167;
            last = motors;
            if (last.Low == 0 && last.High == 0) stopped.Set();
            return 0;
        }
        using var pads = new XInputPads(Read, Write);
        var frame = pads.Poll();
        var state = sample.Decode(2);
        Check(frame[2].DeviceId == state.DeviceId && !frame[0].IsConnected, "XInput frame indexer");
        Check(state.DeviceId == 3 && state.Buttons == InputGamePadButtons.A && state.LeftStick.X == -1 &&
            state.RightStick.Y == 1 && state.RightTrigger == 1, "XInput mapping");
        Check(pads.Capabilities(state).IsConnected && !pads.Vibrate(1, 1, 1, TimeSpan.FromSeconds(1)), "XInput slots");
        Check(pads.Vibrate(3, 1, 0.5f, TimeSpan.FromSeconds(2)) &&
            last.Low == 65535 && last.High == 32768, "Motor amplitudes");
        pads.SetActive(false);
        Check(stopped.WaitOne(0) && !pads.Capabilities(state).IsConnected, "Focus loss should stop vibration");
        pads.SetActive(true);
        pads.Poll();
        stopped.Reset();
        Check(pads.Vibrate(3, 1, 1, TimeSpan.FromMilliseconds(40)) && stopped.WaitOne(1500), "Motor timeout");
        attached = false;
        pads.Poll();
        Check(!pads.Capabilities(state).IsConnected, "Unplug");
        Console.WriteLine("PASS simulated XInput slot, sticks, triggers, motor stop and detach");
    }

    private static void TestTouches(WindowsLegacyHost window)
    {
        var input = (WindowInput)window.Input;
        var touch = input.Touchscreen;
        var origin = new System.Drawing.Point(-100, 20);
        var size = new System.Drawing.Size(480, 288);
        void Send(uint id, uint flags, int x) => touch.Process(new WindowTouch.Contact
            { Id = id, Flags = flags, X = (origin.X + x) * 100, Y = (origin.Y + 33) * 100 }, origin, size);
        InputTouch Next(InputTouchState state)
        {
            Check(input.TryDequeueInputEvent(out var item) && item.Kind == InputEventKind.Touch &&
                item.TouchState.State == state, "Touch order");
            return item.TouchState;
        }
        Check(Marshal.SizeOf(typeof(WindowTouch.Contact)) == (IntPtr.Size == 8 ? 48 : 40), "TOUCHINPUT ABI");
        Check(WindowTouch.FromTouch(0xff5157a1) && !WindowTouch.FromTouch(0xff515700) &&
            !WindowTouch.FromTouch(0), "Touch promotion, pen and real mouse");
        input.DiscardPendingInput();
        Send(0, 2, 16);
        Send(9, 2, 27);
        Send(0, 1, 46);
        int first = Next(InputTouchState.Pressed).Id;
        int second = Next(InputTouchState.Pressed).Id;
        var move = Next(InputTouchState.Moved);
        Check(first != second && move.Id == first && move.HasPreviousPosition &&
            move.PreviousPosition.X == 16 && move.Position.X == 46 && move.Position.Y == 33 &&
            input.GetTouchState().Count == 2, "Two contacts and client coordinates");
        Send(0, 4, 80);
        Check(Next(InputTouchState.Released).Id == first && input.GetTouchState().Count == 1, "Touch up");
        SendMessage(window.WindowHandle, 0x1f, IntPtr.Zero, IntPtr.Zero);
        Send(9, 1, 33);
        Check(Next(InputTouchState.Invalid).Id == second && input.GetTouchState().Count == 0 &&
            !input.TryDequeueInputEvent(out _), "Cancelled contacts must not restart");
        Console.WriteLine("PASS simulated multi-touch and WM_CANCELMODE, hardware maximum {0}", input.MaximumTouchCount);
    }

    private static void TestD3D8ProcessGuard()
    {
        try { using var host = new WindowsLegacyHost("D3D8 guard", 320, 192, GraphicsBackend.Direct3D8); }
        catch (PlatformNotSupportedException)
        {
            Console.WriteLine("PASS Windows.Legacy rejects D3D8 before window creation on x64");
            return;
        }
        throw new Exception("D3D8 accepted a 64-bit process.");
    }

    [DllImport("opengl32.dll", ExactSpelling = true)]
    private static extern void glReadPixels(int x, int y, int width, int height, uint format, uint type, out int pixel);

    [DllImport("opengl32.dll", ExactSpelling = true)]
    private static extern IntPtr wglGetCurrentContext();

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int DescribePixelFormat(IntPtr dc, int index, uint size, out WglNative.PixelFormatDescriptor format);

    // Select the Windows generic software implementation to exercise GL 1.1 without an ICD.
    private static bool SelectGenericOpenGL(IntPtr window)
    {
        const uint generic = 0x40, accelerated = 0x1000;
        const uint required = WglNative.DrawToWindow | WglNative.SupportOpenGL | WglNative.DoubleBuffer | generic;
        IntPtr dc = WglNative.GetDC(window);
        try
        {
            uint size = (uint)Marshal.SizeOf(typeof(WglNative.PixelFormatDescriptor));
            int count = DescribePixelFormat(dc, 1, size, out _);
            for (int i = 1; i <= count; i++)
            {
                if (DescribePixelFormat(dc, i, size, out var format) == 0 || format.ColorBits < 24 ||
                    format.PixelType != WglNative.TypeRgba || (format.Flags & (required | accelerated)) != required)
                    continue;
                Check(WglNative.SetPixelFormat(dc, i, ref format), "Generic WGL pixel format");
                return true;
            }
            return false;
        }
        finally { WglNative.ReleaseDC(window, dc); }
    }

    private static void CheckD3D10Effect(RenderContext context, string catalog)
    {
        var driver = context.GraphicsDriver;
        using var resources = new ResourceManager();
        resources.Register(new RenderEffectResourceLoader());
        if (catalog == null)
        {
            var storage = new LooseAssetStorage(name => typeof(Program).Assembly.GetManifestResourceStream(name)
                ?? throw new FileNotFoundException(name));
            resources.Mount(new AssetPackage("wind.spine", "spine.catalog", storage));
        }
        else
        {
            ShaderReadback.RunCatalog(context, resources, catalog);
            using var targets = ShaderReadback.LoadEffect(resources, "TwoTargets");
            var mrt = driver.RenderDevice.GetEffect(targets.Value);
            Check(mrt.IsSupported == (driver.MaxColorTargets > 1), "Legacy D3D10 MRT support");
            if (mrt.IsSupported) CheckTwoTargets(context, mrt);
        }
        using var shader = catalog == null ? resources.Get<RenderEffectDefinition>(new ResourceId("wind.spine", "TwoColor")).Load()
            : ShaderReadback.LoadEffect(resources, "SpineTwoColor");
        var effect = driver.RenderDevice.GetEffect(shader.Value);
        Check(effect.IsSupported && effect.TryResolveTechnique("Default", out _), "Legacy D3D10 WindFX");
        using var image = driver.CreateImage(1, 1);
        driver.SetImageData(image, new[] { unchecked((int)0xff000000) });
        using var target = driver.CreateRenderTarget(8, 8);
        var scope = context.BorrowGraphics(target);
        try
        {
            var graphics = scope.Graphics;
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            graphics.Clear(Color.Black);
            effect.SetColor("DarkColor", new Color(255, 0, 0));
            using (var state = new RenderEffectAutoState(graphics, effect))
                graphics.DrawImage(image, 0, 0, 8, 8);
            driver.EndFrame();
            var pixels = new int[64];
            driver.GetImageData(target, pixels);
            Check((uint)pixels[36] == 0xff0000ff, "Legacy D3D10 effect pixel");
            // Exercise the converted mesh pipeline and its 10Level9 instance fallback on CLR 2.
            var meshes = (D3D10GraphicsDriver)driver;
            var vertices = new MeshVertex3D[]
            {
                new(new(-1, -1, .5f), default, default, Vector4.One),
                new(new(1, -1, .5f), default, default, Vector4.One),
                new(new(0, 1, .5f), default, default, Vector4.One)
            };
            using var mesh = meshes.CreateMesh(vertices, new uint[] { 0, 1, 2 });
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            graphics.Clear(Color.Black);
            meshes.ClearDepth();
            var shifted = Matrix4x4.Identity;
            shifted.M41 = 3;
            // The CLR 2 conversion lowers the concrete driver's readonly reference to ref.
            var projection = Matrix4x4.Identity;
            meshes.DrawInstances(mesh, new[] { shifted, Matrix4x4.Identity },
                ref projection, null, new Vector4(0, 1, 0, 1));
            driver.EndFrame();
            driver.GetImageData(target, pixels);
            Check((uint)pixels[36] == 0xff00ff00 && (uint)pixels[0] == 0xff000000, "Legacy D3D10 mesh pixels");
            Console.WriteLine("PASS D3D10 WindFX {0}", driver.RenderDevice.RenderEffectApiVersion);
        }
        finally { scope.Dispose(); }
    }

    private static void CheckTwoTargets(RenderContext context, RenderEffect effect)
    {
        var driver = context.GraphicsDriver;
        using var source = driver.CreateImage(1, 1);
        using var detail = driver.CreateImage(1, 1);
        driver.SetImageData(source, new[] { unchecked((int)0xff0000ff) });
        driver.SetImageData(detail, new[] { unchecked((int)0xff00ff00) });
        using var first = driver.CreateRenderTarget(4, 4);
        using var second = driver.CreateRenderTarget(4, 4);
        var scope = context.BorrowGraphics(first, second);
        try
        {
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            effect.SetTexture("DetailTexture", detail);
            using (var state = new RenderEffectAutoState(scope.Graphics, effect))
                scope.Graphics.DrawImage(source, 0, 0, 4, 4);
            driver.EndFrame();
        }
        finally { scope.Dispose(); }
        var pixels = new int[16];
        driver.GetImageData(first, pixels);
        Check((uint)pixels[5] == 0xff0000ff, "Legacy D3D10 first color target");
        driver.GetImageData(second, pixels);
        Check((uint)pixels[5] == 0xff00ff00, "Legacy D3D10 second color target");
    }

    private static void TestWindow(GraphicsBackend backend, bool generic = false, string effectCatalog = null,
        string featureLevel = null, bool originalOnly = false, bool fixedFunction = false)
    {
        using var host = new WindowsLegacyHost(WindEngine.Generated.AppInfo.Title, 480, 288, backend)
        {
            D3D10FeatureLevel = featureLevel,
            UseOriginalD3D10 = originalOnly,
            UseFixedFunctionOpenGL = fixedFunction
        };
        if (generic && !SelectGenericOpenGL(host.WindowHandle))
        {
            Console.WriteLine("SKIP no double-buffered generic OpenGL format");
            return;
        }
        DeviceImage tile = null, panel = null;
        int shutdown = 0, updates = 0;
        int renderThread = Thread.CurrentThread.ManagedThreadId;
        int invoked = 0;
        bool resized = false, canceled = false;

        host.Initialize += () =>
        {
            Check(host.Icon != null && SendMessage(host.WindowHandle, 0x7f, (IntPtr)1, IntPtr.Zero) != IntPtr.Zero,
                "Executable icon was not assigned to the window");
            var driver = host.Context.GraphicsDriver;
            if (backend == GraphicsBackend.Auto)
            {
                backend = driver switch
                {
                    D3D10GraphicsDriver => GraphicsBackend.Direct3D10,
                    D3D9GraphicsDriver => GraphicsBackend.Direct3D9,
                    D3D8GraphicsDriver when IntPtr.Size == 4 => GraphicsBackend.Direct3D8,
                    OpenGLGraphicsDriver => GraphicsBackend.OpenGL,
                    _ => throw new InvalidOperationException("Unexpected Windows.Legacy Auto backend")
                };
                Console.WriteLine("Windows.Legacy Auto selected {0}", backend);
            }
            bool expected = backend switch
            {
                GraphicsBackend.Direct3D8 => driver is D3D8GraphicsDriver,
                GraphicsBackend.Direct3D10 => driver is D3D10GraphicsDriver,
                GraphicsBackend.Direct3D9 => driver is D3D9GraphicsDriver,
                GraphicsBackend.OpenGL => driver is OpenGLGraphicsDriver,
                _ => false
            };
            Check(expected && host.IsRenderThread, "Unexpected graphics driver or thread");
            var caps = host.Context.Capabilities;
            if (backend == GraphicsBackend.Direct3D10)
            {
                if (featureLevel != null)
                    Check(driver.RenderDevice.RenderEffectApiVersion == int.Parse(featureLevel.Replace(".", "")) * 10, "D3D10 feature level");
                CheckD3D10Effect(host.Context, effectCatalog);
            }
            if (backend == GraphicsBackend.OpenGL)
            {
                Check(wglGetCurrentContext() != IntPtr.Zero, "Missing WGL context");
                if (fixedFunction)
                    Check(caps.Pipeline.FixedFunction && !caps.Pipeline.RenderEffects, "Expected fixed-function OpenGL");
                if (generic)
                    Check(driver.RenderDevice.RenderEffectApiVersion == 110 && caps.Pipeline.FixedFunction &&
                        !caps.Targets.RenderToTexture && caps.Geometry.Submission == GeometrySubmission.ClientArrays &&
                        caps.QueryTexture(5, 3).Support == FeatureSupport.Emulated, "Expected the Windows OpenGL 1.1 path");
                Console.WriteLine("OpenGL API={0} fixed={1} targets={2}", driver.RenderDevice.RenderEffectApiVersion,
                    caps.Pipeline.FixedFunction, caps.Targets.RenderToTexture);
            }
            tile = driver.CreateImage(5, 3);
            if (caps.Targets.RenderToTexture) panel = driver.CreateRenderTarget(320, 192);
            else Check(backend == GraphicsBackend.OpenGL, "Expected Direct3D render targets");
            int[] pixels = new int[15];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = unchecked((int)0xff2040e0);
            driver.SetImageData(tile, pixels);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                int id = host.InvokeOnRenderThread(() => Thread.CurrentThread.ManagedThreadId);
                Interlocked.Exchange(ref invoked, id);
            });
        };
        host.UpdateFrame += step =>
        {
            Check(step > TimeSpan.Zero && ++updates < 360, "Update timeout");
            if (updates == 1)
            {
                TestTouches(host);
                var input = host.Input;
                input.DiscardPendingInput();
                // Only address this window. Do not move the user's cursor or send global keys.
                var window = host.WindowHandle;
                SendMessage(window, 0x100, (IntPtr)37, (IntPtr)1);
                SendMessage(window, 0x100, (IntPtr)37, (IntPtr)1);
                SendMessage(window, 0x200, IntPtr.Zero, (IntPtr)((21 << 16) | 12));
                SendMessage(window, 0x101, (IntPtr)37, (IntPtr)unchecked((int)0xc0000001));
                Check(input.TryDequeueInputEvent(out var down) && down.Kind == InputEventKind.Keyboard &&
                    !down.KeyboardState.IsKeyUp(KeyCode.Left), "Missing left down");
                Check(input.TryDequeueInputEvent(out var pointer) && pointer.Kind == InputEventKind.Mouse &&
                    pointer.MouseState.Position.X == 12 && pointer.MouseState.Position.Y == 21, "Pointer order");
                Check(input.TryDequeueInputEvent(out var up) && up.Kind == InputEventKind.Keyboard &&
                    up.KeyboardState.IsKeyUp(KeyCode.Left) && !input.TryDequeueInputEvent(out _), "Key repeat or release");
            }
            if (!resized && host.PresentedFrames >= 2)
            {
                host.SetPreferredWindowSize(640, 384);
                resized = true;
            }
            if (host.PresentedFrames < 6 || Interlocked.CompareExchange(ref invoked, 0, 0) != renderThread) return;
            Check(host.Context.ScreenWidth == 640 && host.Context.ScreenHeight == 384, "Resize");
            if (panel != null)
            {
                int[] frame = new int[320 * 192];
                host.Context.GraphicsDriver.GetImageData(panel, frame);
                CheckPixels(frame[4 * 320 + 4], frame[32 * 320 + 32], frame[60 * 320 + 60]);
            }
            host.Exit();
        };

        void CheckPixels(int background, int textured, int mixed)
        {
            Check((background & 0xffffff) == 0x302010 && (textured & 0xffffff) == 0x2040e0,
                $"Texture upload: background={background:X8}, texture={textured:X8}, blend={mixed:X8}");
            // The Windows GL 1.1 software path truncates blended components by up to one unit.
            int greenTolerance = backend == GraphicsBackend.OpenGL ? 1 : 0;
            Check(Math.Abs((mixed & 255) - 120) <= 1 && Math.Abs(((mixed >> 8) & 255) - 64) <= greenTolerance &&
                Math.Abs(((mixed >> 16) & 255) - 128) <= 1, $"Alpha blending: pixel={mixed:X8}");
        }

        if (backend == GraphicsBackend.OpenGL)
        {
            host.BeforePresent += () =>
            {
                if (host.PresentedFrames < 4 || host.BackBufferWidth != 640) return;
                int Sample(int p)
                {
                    if (panel != null) p *= 2;
                    glReadPixels(p, host.BackBufferHeight - p - 1, 1, 1, 0x1908, 0x1401, out int pixel);
                    return pixel;
                }
                CheckPixels(Sample(4), Sample(32), Sample(60));
            };
        }
        host.DrawFrame += screen =>
        {
            var scope = host.Context.BorrowGraphics(panel);
            try
            {
                var graphics = scope.Graphics;
                graphics.Clear(new Color(16, 32, 48));
                graphics.DrawImage(tile, 16, 16, 160, 160);
                graphics.Color = new Color(16, 64, 224, 128);
                graphics.FillRect(48, 48, 240, 96);
            }
            finally { scope.Dispose(); }
            if (panel != null)
            {
                screen.Clear(Color.Black);
                screen.DrawImage(panel, 0, 0, host.BackBufferWidth, host.BackBufferHeight);
            }
        };
        host.FormClosing += (_, e) =>
        {
            if (!canceled) e.Cancel = canceled = true;
        };
        host.Shutdown += () =>
        {
            panel?.Dispose();
            tile?.Dispose();
            shutdown++;
        };
        host.Run();
        Check(shutdown == 1 && host.Context == null && canceled && resized && host.PresentedFrames >= 6, "Shutdown");
        if (backend == GraphicsBackend.OpenGL)
            Check(wglGetCurrentContext() == IntPtr.Zero, "WGL context survived shutdown");
        Console.WriteLine("{0} presents={1} updates={2}", backend, host.PresentedFrames, updates);
    }

    private static void TestFailure()
    {
        using var host = new WindowsLegacyHost("Callback failure test", 320, 192);
        var expected = new ApplicationException("draw failure");
        int shutdown = 0;
        host.DrawFrame += _ => throw expected;
        host.Shutdown += () => shutdown++;
        try { host.Run(); }
        catch (InvalidOperationException error) when (error.InnerException == expected)
        {
            Check(shutdown == 1 && host.Context == null, "Resource cleanup on failure");
            return;
        }
        throw new InvalidOperationException("Missing callback exception");
    }

    private sealed class TestApp : Application
    {
        private readonly WindowsLegacyHost window;
        private readonly ITextInputHandler text;
        private readonly Action<CursorRequest> setCursor;
        private readonly object device;
        private readonly System.Diagnostics.Stopwatch clock = new();
        private long initialFrames;
        private long CompletedFrames => (long)device.GetType().GetProperty("CompletedFrames",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(device, null);
        internal int Disposed, Drawn, Updates;
        internal TestApp(AppHostServices services, WindowsLegacyHost window) : base(services)
        {
            this.window = window;
            text = services.TextInput;
            setCursor = services.SetCursor;
            Check(services.Interaction != null, "Missing native interactions");
            device = services.Audio;
            RunWhenInactive = true;
            Presentation.Request(new PresentationPolicy(RenderRate.Cap(15), PresentMode.Synced, BackgroundPolicy.Limit(15)));
        }

        protected override void OnInitialize()
        {
            Check(Viewport.PixelWidth == 320 && Viewport.PixelHeight == 192, "Initial viewport");
            Check(!string.IsNullOrEmpty(GetSystemLanguage()), "UI language");
            Registry.SetString("name", "菜单");
            string received = "";
            text.TextInput += (_, e) => received += e.Text;
            text.StartTextInput(new TextInputState("", 0, 0, 20, default, default));
            foreach (char c in "A\b中\uD83D\uDE00") SendMessage(window.WindowHandle, 0x102, (IntPtr)c, (IntPtr)1);
            text.StopTextInput();
            SendMessage(window.WindowHandle, 0x102, (IntPtr)'!', (IntPtr)1);
            Check(received == "A中\uD83D\uDE00", "Committed UTF-16, control filtering and focus");
            var handler = (WindowTextInput)text;
            string preedit = "";
            int cursor = -1;
            text.TextComposition += (_, e) => { preedit = e.Text; cursor = e.SelectionStart; };
            text.StartTextInput(new TextInputState("", 0, 0, 20, default, new TextInputRectangle(12, 8, 2, 20)));
            SendMessage(window.WindowHandle, 0x10d, IntPtr.Zero, IntPtr.Zero);
            Check(handler.IsComposing, "WM_IME_STARTCOMPOSITION");
            handler.ApplyIme(null, "zhong", 3);
            Check(preedit == "zhong" && cursor == 3 && received == "A中\uD83D\uDE00", "Preedit should not commit");
            handler.ApplyIme("中", "wen", 3);
            Check(preedit == "wen" && cursor == 3, "Commit and continue composing");
            SendMessage(window.WindowHandle, 0x10e, IntPtr.Zero, IntPtr.Zero);
            Check(!handler.IsComposing && preedit.Length == 0, "End composition");
            SendMessage(window.WindowHandle, 0x286, (IntPtr)'文', IntPtr.Zero);
            Check(received == "A中\uD83D\uDE00中文", "IME must commit once");
            text.StopTextInput();
            Console.WriteLine("PASS simulated IME preedit, commit, cancellation and WM_IME_CHAR");
            using var image = new System.Drawing.Bitmap(8, 8);
            image.SetPixel(2, 2, System.Drawing.Color.Red);
            using var png = new MemoryStream();
            image.Save(png, System.Drawing.Imaging.ImageFormat.Png);
            var cursorRequest = new CursorRequest(MouseCursorType.Link, new ReadOnlyMemory<byte>(png.ToArray()), 32, 32, 5, 8);
            setCursor(cursorRequest);
            var handle = window.Cursor.Handle;
            Check(window.Cursor.HotSpot.X == 5 && window.Cursor.HotSpot.Y == 8, "Custom PNG cursor hotspot");
            setCursor(cursorRequest);
            Check(window.Cursor.Handle == handle, "Unchanged cursor should keep its handle");
            Cursor.SetSystem(MouseCursorType.Link);
            Check(window.Cursor == System.Windows.Forms.Cursors.Hand, "Return to system cursor");
            Console.WriteLine("PASS custom cursor hotspot, reuse and system fallback");
        }

        protected override void OnUpdate(TimeSpan elapsed)
        {
            Check(Current == this && ++Updates < 240, "Application update");
            if (Updates == 1) window.SetPreferredWindowSize(480, 288);
            if (Drawn <= 3 || Viewport.PixelWidth != 480 || Viewport.PixelHeight != 288) return;
            if (!clock.IsRunning)
            {
                initialFrames = CompletedFrames;
                clock.Start();
            }
            if (clock.ElapsedMilliseconds < 2000) return;
            double rate = (CompletedFrames - initialFrames) / clock.Elapsed.TotalSeconds;
            Console.WriteLine("waveOut completed {0:F0} PCM frames/s", rate);
            Check(rate > 44100 * 0.9 && rate < 44100 * 1.1, "Unexpected waveOut rate");
            RequestExit();
        }

        protected override void OnDraw(DrawingContext graphics, double interpolation)
        {
            Check(window.Context == Render && Render.GraphicsDriver is D3D9GraphicsDriver, "Application context");
            graphics.Clear(new Color(6, 12, 18));
            Drawn++;
            if (Drawn == 3)
                Presentation.Request(new PresentationPolicy(RenderRate.Cap(20), PresentMode.Immediate, BackgroundPolicy.Limit(20)));
            if (Drawn == 4)
                Check(Presentation.Status.ProcessedRevision == 2 && Presentation.Status.Native.Mode == PresentMode.Immediate,
                    "Legacy D3D9 interval change");
        }

        protected override void OnDispose() => Disposed++;
    }

    private static void TestApplication()
    {
        var storage = GameStorage.InDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "run-" + Guid.NewGuid()));
        using var host = new WindowsLegacyHost("Application", 320, 192);
        TestApp app = null;
        int reads = 0;
        host.BeforePresent += () => reads++;
        host.Run(services => app = new TestApp(services, host), storage);
        Check(app.Updates > app.Drawn * 2, "Updates must continue between draws");
        Check(app.Disposed == 1 && host.Context == null && app.Drawn == reads && reads == host.PresentedFrames, "Application shutdown");
        Check(new UserDataRegistry(storage.UserData).GetString("name") == "菜单", "Settings reload");
        Console.WriteLine("PASS Application, UTF-16 text, viewport resize, registry JSON and disposal");
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Console.WriteLine("CLR {0}, {1} bit", Environment.Version, IntPtr.Size * 8);
            Check(Environment.Version.Major == 2 && (args.Length == 0 || int.Parse(args[0]) == IntPtr.Size * 8), "Runtime");
            if (Array.IndexOf(args, "--auto") >= 0)
            {
                var expected = IntPtr.Size == 4
                    ? new[] { GraphicsBackend.Direct3D10, GraphicsBackend.Direct3D9, GraphicsBackend.OpenGL, GraphicsBackend.Direct3D8 }
                    : new[] { GraphicsBackend.Direct3D10, GraphicsBackend.Direct3D9, GraphicsBackend.OpenGL };
                Check(WindowsLegacyHost.AutoBackends().SequenceEqual(expected), "Windows.Legacy Auto fallback order");
                TestWindow(GraphicsBackend.Auto);
                return 0;
            }
            if (Array.IndexOf(args, "--d3d10-levels") >= 0)
            {
                string catalog = args.Length > 2 ? args[2] : null;
                foreach (string level in new[] { "9.1", "9.2", "9.3", "10.0", "10.1" })
                    TestWindow(GraphicsBackend.Direct3D10, effectCatalog: catalog, featureLevel: level);
                TestWindow(GraphicsBackend.Direct3D10, effectCatalog: catalog, featureLevel: "10.0", originalOnly: true);
                return 0;
            }
            if (Array.IndexOf(args, "--d3d10") >= 0)
            {
                TestWindow(GraphicsBackend.Direct3D10);
                return 0;
            }
            if (Array.IndexOf(args, "--opengl") >= 0)
            {
                TestWindow(GraphicsBackend.OpenGL, Array.IndexOf(args, "--generic") >= 0,
                    fixedFunction: Array.IndexOf(args, "--fixed") >= 0);
                return 0;
            }
            Decode();
            TestFileTransfer();
            TestGamepads();
            TestWindow(GraphicsBackend.Direct3D9);
            if (IntPtr.Size != 4) TestD3D8ProcessGuard();
            else if (Array.IndexOf(args, "--d3d8") >= 0) TestWindow(GraphicsBackend.Direct3D8);
            TestFailure();
            TestApplication();
            Console.WriteLine("PASS PNG, input, render thread, resize, texture, blend, readback and shutdown");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
