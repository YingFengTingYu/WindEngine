using WindEngine.Graphics.Direct3D11;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.OpenGL.WebGL;
using WindEngine.Graphics.Rendering;
namespace WindEngine;

public static class TestGraphics
{
    public static IGraphicsDriver Create(IGraphicsDriverHost host)
    {
        if (OperatingSystem.IsBrowser()) return new WebGLGraphicsDriver(new TestWebGLHost(), host.BackBufferWidth, host.BackBufferHeight, offscreen: true);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Use D3D11 on Windows or WebGL in a browser.");
        return new D3D11GraphicsDriver(host, 0, useWarp: Environment.GetEnvironmentVariable("WIND_TEST_HARDWARE") != "1");
    }

    public static int[] ReadArgb(this IGraphicsDriver driver, Image image)
    {
        int width = image.PixelWidth, height = image.PixelHeight;
        int[] pixels = new int[checked(width * height)];
        driver.GetImageData(image, pixels);
        PixelBuffer.SwapRedBlue(pixels);
        return pixels;
    }

    public static ReadOnlySpan<int> ReadFrame(this IGraphicsDriver driver) => driver.ReadArgb(Screen(driver));

    public static void CopyFrameRgba(this IGraphicsDriver driver, Span<byte> destination)
    {
        var target = Screen(driver);
        var data = new int[checked(target.Width * target.Height)];
        driver.GetImageData(target, data);
        System.Runtime.InteropServices.MemoryMarshal.AsBytes(data.AsSpan()).CopyTo(destination);
    }

    private static DeviceImage Screen(IGraphicsDriver driver) => driver switch
    {
        D3D11GraphicsDriver { OffscreenBuffer: { } target } => target,
        WebGLGraphicsDriver web => web.BackBufferImage,
        _ => throw new NotSupportedException("Use an offscreen attachment for screen readback.")
    };
}
