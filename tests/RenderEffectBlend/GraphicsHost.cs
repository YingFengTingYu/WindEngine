using WindEngine.Input;
#if MACOS || IOS || METAL
using WindEngine.Graphics.Metal;
#else
using WindEngine.Graphics.Direct3D10;
using WindEngine.Graphics.Direct3D11;
using WindEngine.Graphics.Direct3D12;
using WindEngine.Graphics.Direct3D8;
using WindEngine.Graphics.Direct3D9;
#endif
using WindEngine.Graphics.Rendering;
using WindEngine;
#if !MACOS && !IOS && !METAL
using System.ComponentModel;
using System.Runtime.InteropServices;
#endif

#if MACOS || IOS || METAL
internal sealed class GraphicsHost : IMetalGraphicsHost, IDisposable
#else
internal sealed class GraphicsHost : IGraphicsDriverHost, IDisposable
#endif
{
    public int DisplayWidth => 64;
    public int DisplayHeight => 32;
    public bool IsFullScreen => false;
    public void SetPreferredWindowSize(int width, int height) { }
    public void SetFullScreen(bool fullScreen) { }
    public void ToggleFullScreen() { }

#if MACOS || IOS || METAL
    public int DrawableWidth => DisplayWidth;
    public int DrawableHeight => DisplayHeight;
    public void InvokeOnMainThread(Action action) => action();
    public T InvokeOnMainThread<T>(Func<T> action) => action();
    public void SetSystemCursor(MouseCursorType cursorType) { }
    public void SetCursorRgba(byte[] rgba, int width, int height, int hotSpotX, int hotSpotY) { }
#if IOS
    public IGraphicsDriver CreateDriver() => MetalGraphicsDriver.CreateDefault(this, MetalPlatform.IOS, ObjCRuntime.Runtime.Arch == ObjCRuntime.Arch.SIMULATOR);
#else
    public IGraphicsDriver CreateDriver() => MetalGraphicsDriver.CreateDefault(this, MetalPlatform.MacOS);
#endif
    public void Dispose() { }
#else
    public GraphicsHost()
    {
        if (Environment.GetCommandLineArgs().Contains("--offscreen")) return;
        WindowHandle = CreateWindowExW(0, "STATIC", "RenderEffectBlend", 0x80000000, 0, 0,
            DisplayWidth, DisplayHeight, 0, 0, 0, 0);
        if (WindowHandle == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    public nint WindowHandle { get; }
    public int BackBufferWidth { get; set; } = 64;
    public int BackBufferHeight => DisplayHeight;
    public bool IsRenderThread => true;
    public void InvokeOnRenderThread(Action action) => action();
    public T InvokeOnRenderThread<T>(Func<T> action) => action();
    public IGraphicsDriver CreateDriver() => Environment.GetCommandLineArgs().Skip(1).FirstOrDefault()?.ToUpperInvariant() switch
    {
        "DIRECT3D10" => new D3D10GraphicsDriver(this, useWarp: Environment.GetCommandLineArgs().Contains("--warp")),
        "DIRECT3D11" => new D3D11GraphicsDriver(this, 0, useWarp: Environment.GetCommandLineArgs().Contains("--warp")),
        "DIRECT3D12" => new D3D12GraphicsDriver(this, 0, useWarp: Environment.GetCommandLineArgs().Contains("--warp")),
        "DIRECT3D8" => CreateD3D8(Environment.GetCommandLineArgs()),
        "DIRECT3D9" when Environment.GetCommandLineArgs().Contains("--legacy") =>
            new D3D9GraphicsDriver(this, new D3D9CompatibilityOptions
            {
                ForcePowerOfTwo = true, DisableShaders = true, DisableVertexBuffers = true, MaxPrimitivesPerBatch = 1
            }),
        null or "DIRECT3D9" => new D3D9GraphicsDriver(this),
        var backend => throw new ArgumentException($"Unknown graphics backend {backend}.")
    };
    private D3D8GraphicsDriver CreateD3D8(string[] args)
    {
        bool legacy = args.Contains("--legacy");
        return new D3D8GraphicsDriver(this, new D3D8CompatibilityOptions
        {
            ForcePowerOfTwo = legacy, DisableVertexBuffers = legacy, DisableRenderTargets = args.Contains("--no-targets"),
            MaxPrimitivesPerBatch = legacy ? 1 : int.MaxValue, Force16BitTextures = args.Contains("--16bit")
        });
    }
    public void Dispose()
    {
        if (WindowHandle != 0) DestroyWindow(WindowHandle);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern nint CreateWindowExW(uint exStyle, string className, string title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint window);
#endif
}
