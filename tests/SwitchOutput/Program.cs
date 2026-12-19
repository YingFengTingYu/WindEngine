using WindEngine;
using WindEngine.App;
using WindEngine.Graphics.Deko3d;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.OpenGL;
using WindEngine.Graphics.OpenGL.Bindings;
using WindEngine.Graphics.Rendering;
using WindEngine.Input;
using WindEngine.Platforms.Switch.Homebrew;
using WindEngine.Platforms.Switch.Homebrew.Input;

internal sealed class OutputProbe(AppHostServices services, int width, int height) : Application(services)
{
    private readonly SwitchInputSource input = (SwitchInputSource)services.Input;
    private int frames;

    private static int Main()
    {
        try
        {
            string mode = File.ReadAllText("/wind-output-case.txt").Trim();
            Console.WriteLine($"[WIND-OUTPUT] START {mode}");
            var (backend, width, height) = mode switch
            {
                "Deko3d-720" => (GraphicsBackend.Deko3d, 1280, 720),
                "Deko3d-1080" => (GraphicsBackend.Deko3d, 1920, 1080),
                "OpenGL-720" => (GraphicsBackend.OpenGL, 1280, 720),
                "OpenGL-1080" => (GraphicsBackend.OpenGL, 1920, 1080),
                _ => throw new ArgumentException(mode)
            };
            var options = new SwitchHostOptions("sdmc:/switch/wind-output")
            {
                GraphicsBackend = backend,
                SaveMode = SwitchSaveMode.DevelopmentSd,
                EnableAudio = false
            };
            foreach (var (w, h) in new[] { (0, 720), (1280, -1), (1920, 720), (1280, 1080), (1600, 900) })
            {
                try
                {
                    using var invalid = new SwitchHost(_ => throw new Exception("Invalid size reached app factory."),
                        options with { OutputWidth = w, OutputHeight = h });
                    throw new Exception($"Accepted {w}x{h}.");
                }
                catch (ArgumentOutOfRangeException e) when (e.Message.Contains("OutputWidth")) { }
            }
            // Leave both properties unset for the 720p regression test.
            if (height == 1080) options = options with { OutputWidth = width, OutputHeight = height };
            using (var host = new SwitchHost(s => new OutputProbe(s, width, height), options))
            {
                Check(backend == GraphicsBackend.Deko3d
                    ? host.Application.Render.GraphicsDriver is Deko3dGraphicsDriver
                    : host.Application.Render.GraphicsDriver is OpenGLGraphicsDriver, "Unexpected graphics driver.");
                host.Run();
                Check(((OutputProbe)host.Application).frames == 3, "Presentation did not complete.");
            }
            Console.WriteLine($"[WIND-OUTPUT] PASS {mode} size={width}x{height} frames=3 pixels=18");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[WIND-OUTPUT] FAIL {error}");
            return 1;
        }
    }

    protected override unsafe void OnInitialize()
    {
        var driver = Render.GraphicsDriver;
        uint nativeWidth, nativeHeight;
        Check(Libnx.Nx.nwindowGetDimensions(Libnx.Nx.nwindowGetDefault(), &nativeWidth, &nativeHeight) == 0 &&
            nativeWidth == width && nativeHeight == height, $"NWindow {nativeWidth}x{nativeHeight}");
        Check(driver.BackBufferWidth == width && driver.BackBufferHeight == height &&
            driver.DisplayWidth == width && driver.DisplayHeight == height &&
            Viewport.PixelWidth == width && Viewport.PixelHeight == height, "Drawable mismatch.");
        Check(Viewport.LogicalBounds.Width == 1280 && Viewport.LogicalBounds.Height == 720, "Logical size changed.");

        var sample = new SwitchNative.InputSnapshot { MouseConnected = 1 };
        input.Update(sample, true);
        sample.MouseX = 640;
        sample.MouseY = 360;
        input.Update(sample, true);
        CheckPointer(input.GetMouseState().Position, 640, 360);
        sample.TouchCount = 1;
        sample.Touches[1] = 960;
        sample.Touches[2] = 540;
        input.Update(sample, true);
        CheckPointer(input.GetTouchState().Single().Position, 960, 540);
        sample.Touches[1] = 1280;
        sample.Touches[2] = -1;
        input.Update(sample, true);
        CheckPointer(input.GetTouchState().Single().Position, 1279, 0);
        input.Update(default, true);
        Console.WriteLine($"[WIND-OUTPUT] window={nativeWidth}x{nativeHeight} logical=1280x720 mouse+touch=ok invalid=5");
    }

    private void CheckPointer(InputPoint point, int x, int y)
    {
        var logical = Viewport.Transform.PixelsToLogical(point.X, point.Y);
        Check(point.X == x * width / 1280f && point.Y == y * height / 720f && logical.X == x && logical.Y == y,
            $"Expected HID ({x},{y}), got {point} -> {logical}.");
    }

    protected override unsafe void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(new Color(32, 64, 96));
        graphics.Color = new Color(224, 16, 48);
        graphics.FillRect(0, 0, 320, 180);
        graphics.Color = new Color(24, 208, 80);
        graphics.FillRect(960, 540, 320, 180);
        graphics.Color = new Color(64, 80 + frames, 240);
        graphics.FillRect(600, 320, 80, 80);

        // Submit the engine batch before reading the actual swap image. SwitchHost performs the flip.
        var pixels = new uint[width * height];
        fixed (uint* pointer = pixels)
        {
            if (Render.GraphicsDriver is Deko3dGraphicsDriver dk)
            {
                dk.Present();
                Check(Deko3dNative.ReadTexture(0, pointer, pixels.Length * sizeof(uint)) != 0, "Deko3D readback failed.");
            }
            else
            {
                ((OpenGLGraphicsDriver)Render.GraphicsDriver).Present();
                using var gl = OpenGLApi.GetApi(SwitchNative.GetProcAddress);
                gl.ReadPixels(0, 0, (uint)width, (uint)height, PixelFormat.Rgba, PixelType.UnsignedByte, pointer);
                Check((uint)gl.GetError() == 0, "OpenGL readback failed.");
            }
        }

        // Both backends use a lower-left origin for the raw screen image.
        uint Read(int x, int y) => pixels[(height - 1 - y) * width + x];
        void Pixel(int x, int y, uint expected)
        {
            uint actual = Read(x, y);
            Check(actual == expected, $"({x},{y}) expected={expected:X8} actual={actual:X8}");
        }
        Pixel(0, 0, 0xFF3010E0);
        Pixel(width / 4 - 1, height / 4 - 1, 0xFF3010E0);
        Pixel(width / 4, height / 4, 0xFF604020);
        Pixel(width / 2, height / 2, 0xFFF05040 + (uint)(frames << 8));
        Pixel(width * 3 / 4, height * 3 / 4, 0xFF50D018);
        Pixel(width - 1, height - 1, 0xFF50D018);
        Console.WriteLine($"[WIND-OUTPUT] frame={frames} abgr={Read(0, 0):X8},{Read(width / 2, height / 2):X8},{Read(width - 1, height - 1):X8}");
        if (++frames == 3) RequestExit();
    }

    private static void Check(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
    }
}
