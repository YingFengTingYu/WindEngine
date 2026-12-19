using System.Runtime.InteropServices;
using WindEngine;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Gnm;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;

internal static class Program
{
    private static int checks;

    private static int Main()
    {
        try
        {
            Console.WriteLine("GNM managed startup");
            Run();
            Console.WriteLine($"GNM managed PASS samples={checks} flips=3");
            return 0;
        }
        catch (Exception error)
        {
            Console.WriteLine($"GNM managed FAIL {error}");
            return 2;
        }
    }

    private static int Rgba(int r, int g, int b, int a = 255) => r | g << 8 | b << 16 | a << 24;

    private static void Pixel(string name, int[] data, int stride, int x, int y, int expected)
    {
        int actual = data[y * stride + x];
        Console.WriteLine($"GNM {name} x={x} y={y} expected={expected:x8} actual={actual:x8}");
        for (int shift = 0; shift < 32; shift += 8)
            if (Math.Abs((byte)(actual >> shift) - (byte)(expected >> shift)) > 1)
                throw new InvalidOperationException($"Wrong pixel in {name}.");
        checks++;
    }

    private static void CheckTransfers(GnmGraphicsDriver driver, DeviceImage target, DeviceImage texture)
    {
        var device = driver.RenderDevice;
        var data = new int[target.Width * target.Height];
        using var view = driver.CreateImage(texture, 1, 1, 3, 1);
        driver.SetImageData(texture, new int[15]);
        driver.SetImageData(view, new Rect(0, 0, 3, 1), new byte[] { 128, 32, 0, 128, 128, 32, 0, 128, 128, 32, 0, 128 });
        using var copy = driver.CreateImageCopy(view);
        driver.GetImageData(copy, data);
        Pixel("copy-view", data, 3, 2, 0, Rgba(128, 32, 0, 128));
        using var packed = driver.CreateImage([0xf800, 0x07e0, 0x001f, 0xffff], 2, 2, PixelFormat.kPixelFormat_RGB565);
        driver.GetImageData(packed, data);
        Pixel("rgb565", data, 2, 0, 1, Rgba(0, 0, 255));

        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        device.BindTargets(new RenderTargetBinding(target));
        device.Clear(Color.Transparent);
        bool feedbackRejected = false;
        try { device.Blt(target, 0, 0, new Rect(0, 0, 10, 10), Color.White, 0); }
        catch (InvalidOperationException) { feedbackRejected = true; }
        if (!feedbackRejected) throw new Exception("Accepted render target feedback.");
        Console.WriteLine("GNM rejected render target feedback");
        using (var scope = driver.Context.BorrowGraphics(target))
        {
            var drawing = scope.Graphics;
            drawing.SetClipRect(new Rect(4, 4, 20, 18));
            drawing.ColorizeImages = true;
            drawing.Color = new Color(255, 255, 255, 128);
            drawing.DrawImage(view, 0, 0, 32, 31);

            // Flipside draws transformed sprites and updates a padded composite region.
            drawing.ClearClipRect();
            drawing.LinearBlend = false;
            var rotation = new Transform2D(0, -12, 72, 12, 0, 50, 0, 0, 1);
            drawing.BltMatrix(packed, ref rotation, drawing.ClippingRectangle, Color.White,
                DrawMode.Normal, new Rect(0, 0, 2, 2));
            var region = new Transform2D(10, 0, 40, 0, 8, 70, 0, 0, 1);
            drawing.BltMatrix(texture, ref region, drawing.ClippingRectangle, Color.White,
                DrawMode.Additive, new Rect(1, 1, 3, 1));
        }
        device.ClearRect(new Rect(10, 10, 2, 2));
        driver.EndFrame();
        driver.GetImageData(target, data);
        Pixel("atlas-tint-alpha", data, target.Width, 16, 15, Rgba(64, 16, 0, 64));
        Pixel("clip", data, target.Width, 25, 15, 0);
        Pixel("clear-rect", data, target.Width, 11, 11, 0);
        Pixel("rotated-red", data, target.Width, 78, 44, Rgba(255, 0, 0));
        Pixel("rotated-green", data, target.Width, 78, 56, Rgba(0, 255, 0));
        Pixel("rotated-blue", data, target.Width, 66, 44, Rgba(0, 0, 255));
        Pixel("padded-additive-alpha", data, target.Width, 40, 70, Rgba(128, 32, 0, 0));

        var camera = Transform2D.Identity;
        camera.Translate(5, 9);
        driver.BeginFrame(0, RenderSortMode.Immediate, RenderRasterizerMode.Default, camera);
        device.Clear(Color.Black);
        device.FillRect(new Rect(0, 0, 6, 6), Color.White, 0);
        driver.EndFrame();
        driver.GetImageData(target, data);
        Pixel("camera-clear", data, target.Width, 0, 0, Rgba(0, 0, 0));
        Pixel("camera-offset", data, target.Width, 8, 12, Rgba(255, 255, 255));
        device.BindTargets(RenderTargetBinding.Screen);
    }

    private static void Quad(RenderDevice device, Image image, int x, int y, int w, int h,
        bool linear = false, bool mirror = false)
    {
        float left = mirror ? 1 : 0, right = 1 - left;
        Span<TriVertex> vertices = stackalloc TriVertex[4]
        {
            new(x, y, left, 0), new(x + w, y, right, 0),
            new(x, y + h, left, 1), new(x + w, y + h, right, 1)
        };
        device.BltTexturedQuad(image, vertices, new FRect(x, y, w, h), Color.White, 0, 0, 0, linear);
    }

    private static void Run()
    {
        using var driver = new GnmGraphicsDriver();
        using var context = new RenderContext(driver);
        var device = driver.RenderDevice;
        using var target = driver.CreateRenderTarget(123, 97);
        using var dynamicImage = driver.CreateImage(5, 3);
        using var pattern = driver.CreateImage(2, 2);
        driver.SetImageData(pattern, [Rgba(255, 0, 0), Rgba(0, 255, 0), Rgba(0, 0, 255), -1]);
        CheckTransfers(driver, target, dynamicImage);

        // The same three frames as the native control. Draw through the public WindEngine API.
        int[] pixels = new int[driver.BackBufferWidth * driver.BackBufferHeight];
        var triangle = new TriangleVertices[1];
        for (int frame = 0; frame < 3; ++frame)
        {
            Console.WriteLine($"GNM submit frame={frame}");
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            device.BindTargets(new RenderTargetBinding(target));
            Quad(device, pattern, 0, 0, target.Width, target.Height, mirror: true);
            device.BindTargets(RenderTargetBinding.Screen);
            device.Clear(new Color(32, 64, 96));
            if (frame == 2)
            {
                // Cross both the C# batch boundary and the 65,536-vertex native buffer.
                for (int i = 0; i < 11000; ++i)
                    device.FillRect(new Rect(600, 620, 1, 1), Color.Black, 0);
                device.FillRect(new Rect(600, 620, 50, 45), new Color(112, 176, 208), 0);
            }
            Quad(device, pattern, 40, 40, 320, 320);
            Quad(device, pattern, 40, 410, 160, 160);
            Quad(device, pattern, 220, 410, 140, 160);
            Quad(device, pattern, 400, 40, 321, 321, linear: true);
            var tint = new Color(255, 64, 0, 128);
            device.FillRect(new Rect(780, 40, 410, 140), tint, (int)DrawMode.Normal);
            device.FillRect(new Rect(780, 210, 410, 140), tint, (int)DrawMode.Additive);
            device.FillRect(new Rect(780, 380, 410, 140), tint, (int)DrawMode.Screen);
            uint color = (uint)(0xff1900d2 | (70 * frame << 8));
            triangle[0][0] = new TriVertex(400, 420, 0, 0, color);
            triangle[0][1] = new TriVertex(680, 420, 0, 0, color);
            triangle[0][2] = new TriVertex(400, 660, 0, 0, color);
            device.BltTriangles(null, triangle, 1, new FRect(0, 0, 1280, 720), Color.White, 0, 0, 0, false);
            Quad(device, target, 920, 545, 246, 150);
            device.FillRect(new Rect(790, 545, 100, 60), tint, (int)DrawMode.Multiply);
            device.FillRect(new Rect(790, 625, 100, 60), tint, (int)DrawMode.SourceAlphaDestinationAlpha);
            for (int edit = 0; edit < 2; ++edit)
            {
                int[] updated = new int[15];
                for (int i = 0; i < updated.Length; ++i)
                    updated[i] = Rgba(200 - 99 * edit, 22 * frame, 25 * (i / 5));
                driver.SetImageData(dynamicImage, updated);
                Quad(device, dynamicImage, 40 + 175 * edit, 600, 150, 90);
            }
            driver.EndFrame();
            driver.ReadBackBuffer(pixels);
            void Check(string name, int x, int y, int expected) =>
                Pixel(name, pixels, driver.BackBufferWidth, x, y, expected);

            Check("background", 20, 20, Rgba(32, 64, 96));
            Check("point-red", 100, 100, Rgba(255, 0, 0));
            Check("point-green", 290, 100, Rgba(0, 255, 0));
            Check("point-blue", 100, 290, Rgba(0, 0, 255));
            Check("point-white", 290, 290, -1);
            Check("batch2", 60, 540, Rgba(0, 0, 255));
            Check("batch3", 300, 440, Rgba(0, 255, 0));
            Check("bilinear", 560, 200, Rgba(128, 128, 128));
            Check("normal", 820, 90, Rgba(144, 64, 48));
            Check("additive", 820, 280, Rgba(160, 96, 96));
            Check("screen", 820, 450, Rgba(144, 88, 96));
            Check("inside", 430, 440, Rgba(25, 70 * frame, 210));
            Check("outside", 655, 630, Rgba(32, 64, 96));
            if (frame == 2) Check("vertex-rollover", 625, 640, Rgba(112, 176, 208));
            Check("offscreen-green", 945, 565, Rgba(0, 255, 0));
            Check("offscreen-red", 1100, 565, Rgba(255, 0, 0));
            Check("offscreen-blue", 1100, 670, Rgba(0, 0, 255));
            Check("multiply", 800, 560, Rgba(32, 40, 48));
            Check("source-dest", 800, 650, Rgba(160, 96, 96));
            Check("before-update", 100, 670, Rgba(200, 22 * frame, 50));
            Check("after-update", 250, 670, Rgba(101, 22 * frame, 50));
            if (frame == 2) File.WriteAllBytes("/data/gnm-managed.rgba", MemoryMarshal.AsBytes(pixels.AsSpan()));
            driver.Present();
            Console.WriteLine($"GNM flip frame={frame} confirmed");
        }
    }
}
