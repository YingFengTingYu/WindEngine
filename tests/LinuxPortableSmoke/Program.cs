using System;
using System.Reflection;
using System.Runtime.Versioning;
using WindEngine;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Platforms.Linux;

static class Program
{
    public static void Main(string[] args)
    {
        if (args.Length != 3)
            throw new ArgumentException("Usage: LinuxPortableSmoke <expected-tfm> <X11|Wayland> <OpenGL|OpenGLES|Vulkan>");
        var backend = Enum.Parse<GraphicsBackend>(args[2]);
        var tfm = typeof(LinuxHost).Assembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName;
        if (tfm != args[0]) throw new InvalidOperationException("Wrong Linux asset: " + tfm);
        string text = "A😀\ud800Σ";
        int[] expected = [0x41, 0x1f600, 0xfffd, 0x3a3];
        if (!LinuxText.EnumerateScalars(text).SequenceEqual(expected) ||
            LinuxText.CountScalars(text) != expected.Length ||
            LinuxText.CountScalars(text.AsSpan(0, 2)) != 2 ||
            LinuxText.IsScalar(0xd800) || !LinuxText.IsScalar(0x10ffff))
            throw new InvalidOperationException("Incorrect Unicode scalar decoding");
        var host = new LinuxHost(new LinuxWindowOptions {
            ApplicationId = "wind-linux-portable-smoke",
            Width = 128,
            Height = 128,
            EnableAudio = false,
            EnableMicrophone = false,
            WindowSystem = (LinuxWindowSystem)Enum.Parse(typeof(LinuxWindowSystem), args[1]),
            Backend = backend
        });
        host.Run(services => new Smoke(services));
        if (host.ActiveGraphicsBackend != backend)
            throw new InvalidOperationException("Unexpected graphics backend: " + host.ActiveGraphicsBackend);
        Console.WriteLine($"PASS {tfm} {args[1]}/{host.ActiveGraphicsBackend}: draw, readback, present and exit");
    }

    private sealed class Smoke(AppHostServices services) : Application(services)
    {
        private int frames;
        protected override void OnInitialize() => RunWhenInactive = true;
        protected override void OnDraw(DrawingContext graphics, double interpolation)
        {
            graphics.Clear(new Color(26, 72, 94));
            if (++frames != 3) return;
            using var target = Render.CreateSceneRenderTarget(16, 16);
            using (var scope = Render.BorrowGraphics(target))
                scope.Graphics.Clear(new Color(26, 72, 94));
            int[] pixels = new int[256];
            Render.GraphicsDriver.GetImageData(target, pixels);
            if (pixels[128] != unchecked((int)0xFF5E481A))
                throw new InvalidOperationException("Unexpected render readback: " + pixels[128].ToString("X8"));
            RequestExit();
        }
    }
}
