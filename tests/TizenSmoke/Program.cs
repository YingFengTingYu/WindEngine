using System.Runtime.InteropServices;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Graphics.OpenGL;
using WindEngine.Graphics.OpenGL.Bindings;
using WindEngine.Graphics.Rendering;
using WindEngine.Input;
using WindEngine.Platforms.Tizen;
using WindEngine.Samples;

// Linux/Mesa control test. Tizen NUI normally creates the EGL context and owns swaps.
// Use the real Hello application and the Tizen loader, without pretending to emulate its shell.
int version = args is ["2"] ? 2 : 3;
using var egl = new MesaPbuffer(version);
if (TizenEgl.GetDrawableSize(1, 1) != (640, 360))
    throw new InvalidOperationException("Tizen EGL loader did not query the actual drawable.");
using var gl = OpenGLApi.GetApi(TizenEgl.GetProcAddress);
using var driver = new OpenGLESGraphicsDriver(new Host(), gl);
string root = Path.Combine(Path.GetTempPath(), "wind-tizen-smoke-" + Guid.NewGuid().ToString("N"));
try
{
    var storage = GameStorage.InDirectory(root);
    using var app = AppHostServices.Create(s => new HelloApp(s),
        new AppHostServices(driver, new EmptyInput(), new UserDataRegistry(storage.UserData), _ => { })
        {
            Storage = storage,
            OpenResourceFile = path => File.OpenRead(Path.Combine(AppContext.BaseDirectory, path))
        });
    app.Resize(640, 360, 640, 360);
    app.Initialize();
    if (!app.Tick(TimeSpan.FromMilliseconds(17))) throw new InvalidOperationException("Hello did not render.");
    driver.Present();
    unsafe
    {
        byte[] rgba = new byte[640 * 360 * 4];
        fixed (byte* pixels = rgba)
            gl.ReadPixels(0, 0, 640, 360, PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
        if (gl.GetError() != 0) throw new InvalidOperationException("GL readback failed.");
        if (rgba[0] != 25 || rgba[1] != 38 || rgba[2] != 60 || !Enumerable.Range(0, rgba.Length / 4).Any(i => rgba[i * 4] > 220))
            throw new InvalidOperationException("Readback did not include Hello background and glyphs.");
    }
    app.SetActive(false);
    if (app.Tick(TimeSpan.FromMilliseconds(17))) throw new InvalidOperationException("Rendered while paused.");
    app.SetActive(true);
    if (!app.Tick(TimeSpan.FromMilliseconds(17))) throw new InvalidOperationException("Did not resume.");
    Console.WriteLine($"PASS Hello via Tizen EGL loader, requested GLES {version}; .NET {Environment.Version}");
}
finally { if (Directory.Exists(root)) Directory.Delete(root, true); }

sealed class Host : IGraphicsDriverHost
{
    public nint WindowHandle => 0;
    public int BackBufferWidth => 640;
    public int BackBufferHeight => 360;
    public int DisplayWidth => 640;
    public int DisplayHeight => 360;
    public bool IsFullScreen => true;
    public bool IsRenderThread => true;
    public void InvokeOnRenderThread(Action action) => action();
    public T InvokeOnRenderThread<T>(Func<T> action) => action();
    public void SetPreferredWindowSize(int width, int height) { }
    public void SetFullScreen(bool fullScreen) { }
    public void ToggleFullScreen() { }
}

sealed class EmptyInput : IInputSource
{
    public int? MaximumTouchCount => 0;
    public InputKeyboardState GetKeyboardState() => InputKeyboardState.Empty;
    public InputMouseState GetMouseState() => default;
    public IReadOnlyList<InputTouch> GetTouchState() => [];
}

sealed class MesaPbuffer : IDisposable
{
    private readonly nint display, context, surface;
    public MesaPbuffer(int version)
    {
        display = eglGetDisplay(0);
        try
        {
            Check(display != 0 && eglInitialize(display, out _, out _) != 0, "initialize");
            Check(eglBindAPI(0x30A0) != 0, "bind GLES");
            Check(eglChooseConfig(display,
                [0x3033, 1, 0x3040, version == 2 ? 4 : 64, 0x3024, 8, 0x3023, 8, 0x3022, 8, 0x3021, 8, 0x3038],
                out nint config, 1, out int count) != 0 && count == 1, "choose config");
            surface = eglCreatePbufferSurface(display, config, [0x3057, 640, 0x3056, 360, 0x3038]);
            context = eglCreateContext(display, config, 0, [0x3098, version, 0x3038]);
            Check(surface != 0 && context != 0 && eglMakeCurrent(display, surface, surface, context) != 0, "make current");
        }
        catch { Dispose(); throw; }
    }

    private static void Check(bool ok, string stage)
    {
        if (!ok) throw new InvalidOperationException($"Mesa EGL {stage} failed: 0x{eglGetError():X4}.");
    }

    public void Dispose()
    {
        if (display == 0) return;
        eglMakeCurrent(display, 0, 0, 0);
        if (context != 0) eglDestroyContext(display, context);
        if (surface != 0) eglDestroySurface(display, surface);
        eglTerminate(display);
    }

    [DllImport("libEGL.so.1")] private static extern nint eglGetDisplay(nint device);
    [DllImport("libEGL.so.1")] private static extern uint eglInitialize(nint display, out int major, out int minor);
    [DllImport("libEGL.so.1")] private static extern uint eglBindAPI(uint api);
    [DllImport("libEGL.so.1")] private static extern uint eglChooseConfig(nint display, int[] attrs, out nint config, int limit, out int count);
    [DllImport("libEGL.so.1")] private static extern nint eglCreatePbufferSurface(nint display, nint config, int[] attrs);
    [DllImport("libEGL.so.1")] private static extern nint eglCreateContext(nint display, nint config, nint share, int[] attrs);
    [DllImport("libEGL.so.1")] private static extern uint eglMakeCurrent(nint display, nint draw, nint read, nint context);
    [DllImport("libEGL.so.1")] private static extern uint eglDestroyContext(nint display, nint context);
    [DllImport("libEGL.so.1")] private static extern uint eglDestroySurface(nint display, nint surface);
    [DllImport("libEGL.so.1")] private static extern uint eglTerminate(nint display);
    [DllImport("libEGL.so.1")] private static extern int eglGetError();
}
