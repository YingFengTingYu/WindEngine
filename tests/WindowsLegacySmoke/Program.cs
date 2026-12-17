using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Graphics.Direct3D8;
using WindEngine.Graphics.Direct3D9;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Input;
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

    private static void TestWindow(GraphicsBackend backend)
    {
        using var host = new WindowsLegacyHost(WindEngine.Generated.AppInfo.Title, 480, 288, backend);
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
            Check((backend == GraphicsBackend.Direct3D8 ? driver is D3D8GraphicsDriver : driver is D3D9GraphicsDriver)
                && host.IsRenderThread, "Unexpected graphics driver or thread");
            tile = driver.CreateImage(4, 4);
            panel = driver.CreateRenderTarget(320, 192);
            int[] pixels = new int[16];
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
            int[] frame = new int[320 * 192];
            host.Context.GraphicsDriver.GetImageData(panel, frame);
            int background = frame[4 * 320 + 4], textured = frame[32 * 320 + 32], mixed = frame[60 * 320 + 60];
            Check((background & 0xffffff) == 0x302010 && (textured & 0xffffff) == 0x2040e0, "Texture upload");
            Check(Math.Abs((mixed & 255) - 120) <= 1 && ((mixed >> 8) & 255) == 64 &&
                Math.Abs(((mixed >> 16) & 255) - 128) <= 1, "Alpha blending");
            host.Exit();
        };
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
            screen.Clear(Color.Black);
            screen.DrawImage(panel, 0, 0, host.BackBufferWidth, host.BackBufferHeight);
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
