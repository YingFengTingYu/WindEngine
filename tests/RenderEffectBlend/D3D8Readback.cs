#if WINDOWS
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindEngine;
using WindEngine.App.Storage;
using WindEngine.Platforms.Windows;
using WindEngine.Graphics.Direct3D8;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;

internal static class D3D8Readback
{
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "swapChain")]
    private static extern ref nint Chain(D3D8GraphicsDriver driver);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "ResetDevice")]
    private static extern void Reset(D3D8GraphicsDriver driver);

    public static void CheckProcess()
    {
        bool x86 = RuntimeInformation.ProcessArchitecture == Architecture.X86;
        string data = Directory.CreateTempSubdirectory("WindEngine-D3D8-").FullName;
        try
        {
            var options = new WindowOptions("D3D8 selection", data)
            {
                Width = 320,
                Height = 192,
                Backend = GraphicsBackend.Direct3D8,
                EnableAudio = false
            };
            if (x86)
            {
                using var selected = new WindowsHost(options);
                if (selected.GraphicsBackendName != "Direct3D8") throw new Exception("Explicit D3D8 selection failed.");
            }
            else
            {
                ExpectX86Required(() => new WindowsHost(options));
                using var direct = new GraphicsHost();
                ExpectX86Required(() => new D3D8GraphicsDriver(direct));
            }

            var settings = new UserDataRegistry(GameStorage.InDirectory(data).UserData);
            settings.SetString("graphics.backend", "Direct3D8");
            using var automatic = new WindowsHost(options with { Backend = GraphicsBackend.Auto }, registry: settings);
            if ((automatic.GraphicsBackendName == "Direct3D8") != x86 || settings.GetString("graphics.backend") != "Direct3D8")
                throw new Exception("Saved D3D8 preference was misapplied or changed.");
            Console.WriteLine($"PASS {RuntimeInformation.ProcessArchitecture} D3D8 selection, saved preference -> {automatic.GraphicsBackendName}");
        }
        finally { Directory.Delete(data, true); }

        static void ExpectX86Required(Func<IDisposable> create)
        {
            try { using var unexpected = create(); }
            catch (PlatformNotSupportedException error) when (error.Message.Contains("x86")) { return; }
            throw new Exception("A non-x86 process accepted Direct3D8.");
        }
    }

    public static void Run(RenderContext context, GraphicsHost host, bool legacy, bool packed, bool noTargets)
    {
        var driver = (D3D8GraphicsDriver)context.GraphicsDriver;
        host.BackBufferWidth += 8;
        driver.OnClientSizeChanged();
        driver.Present();
        if (driver.BackBufferWidth != host.BackBufferWidth) throw new Exception("Screen resize failed.");
        Console.WriteLine(Chain(driver) != 0 ? "D3D8 additional swap chain active." : "D3D8 resize fallback.");
        var caps = context.Capabilities;
        if (!caps.Pipeline.FixedFunction || caps.Pipeline.ProgrammableShaders || caps.Pipeline.RenderEffects ||
            caps.Mesh.StaticMesh || caps.Compute || caps.Targets.Msaa4x != FeatureSupport.Unsupported ||
            caps.QueryTexture(caps.Textures.MaxWidth + 1, 1).Available)
            throw new Exception("Unexpected D3D8 capabilities.");
        if (!packed)
        {
            if (legacy) LegacyReadback.Run(context);
            else LegacyReadback.VerifyDrawing(context);
        }

        var layout = caps.QueryTexture(5, 3);
        long before = context.Memory.TextureBytes;
        using var image = driver.CreateImage(5, 3);
        if (context.Memory.TextureBytes - before != layout.Width * layout.Height * (packed ? 2 : 4))
            throw new Exception("Unexpected texture allocation.");
        const int red = unchecked((int)0xff0000ff), green = unchecked((int)0xff00ff00);
        driver.SetImageData(image, Enumerable.Repeat(red, 15).ToArray());
        using var view = driver.CreateImage(image, 2, 1, 3, 2);
        driver.SetImageData(view, new Rect(2, 1, 1, 1), new[] { green });
        int[] actual = new int[15];
        driver.GetImageData(image, actual);
        if (actual[14] != green || actual.Take(14).Any(p => p != red)) throw new Exception("View upload.");
        if (noTargets && (caps.Targets.RenderToTexture || caps.QueryTexture(5, 3, TextureUsage.RenderTarget).Available))
            throw new Exception("D3D8 reported unavailable render targets as supported.");
        if (!caps.Targets.RenderToTexture)
        {
            try { using var unexpected = driver.CreateRenderTarget(5, 3); }
            catch (NotSupportedException)
            {
                driver.Present();
                Console.WriteLine("D3D8 screen-only fallback PASS.");
                return;
            }
            throw new Exception("Unexpected D3D8 render target.");
        }

        using var target = driver.CreateRenderTarget(5, 3);
        using var scope = context.BorrowGraphics(target);
        var graphics = scope.Graphics;
        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        graphics.Clear(Color.Black);
        graphics.SetClipRect(1, 0, 4, 3);
        graphics.DrawImage(image, 0, 0);
        graphics.DrawMode = DrawMode.Additive;
        graphics.Color = new Color(0, 255, 0);
        graphics.FillRect(0, 0, 2, 1);
        graphics.ClearRect(2, 1, 1, 1);
        driver.EndFrame();
        driver.GetImageData(target, actual);
        if (actual[0] != unchecked((int)0xff000000) || actual[1] != (red | green) ||
            actual[2] != red || actual[7] != 0 || actual[14] != green)
            throw new Exception("D3D8 clipping or blending: " + string.Join(",", actual.Select(p => p.ToString("X8"))));
        driver.SetImageData(target, new Rect(3, 1, 1, 1), new[] { green });
        actual[8] = green;
        int[] restored = new int[15];
        using var borrowed = context.BorrowRenderTarget(16, 16);
        var temporary = borrowed.Image;
        var spare = context.BorrowRenderTarget(16, 16);
        var idle = spare.Image;
        spare.Dispose();
        foreach (int change in new[] { 16, -8, 8 })
        {
            nint beforeChain = Chain(driver);
            host.BackBufferWidth += change;
            driver.OnClientSizeChanged();
            if (beforeChain != 0 && (Chain(driver) == 0 || Chain(driver) == beforeChain))
                throw new Exception("The presentation chain was not replaced.");
            if (beforeChain != 0 && (borrowed.WasReset || idle.IsDisposed))
                throw new Exception("Ordinary resize invalidated the target pool.");
            driver.GetImageData(target, restored);
            if (driver.BackBufferWidth != host.BackBufferWidth || !restored.SequenceEqual(actual))
                throw new Exception("Offscreen content changed during resize.");
            driver.Present();
        }
        Reset(driver);
        if (!borrowed.WasReset || !idle.IsDisposed || borrowed.Image != temporary)
            throw new Exception("D3D8 reset did not retire temporary content.");
        borrowed.Dispose();
        if (!temporary.IsDisposed) throw new Exception("D3D8 returned a stale lease.");
        if (Chain(driver) != 0) throw new Exception("Reset kept a stale presentation chain.");
        driver.GetImageData(target, restored);
        if (driver.BackBufferWidth != host.BackBufferWidth || !restored.SequenceEqual(actual))
            throw new Exception("Reset lost render-target content or changed untouched pixels.");
        driver.BeginFrame(0, RenderSortMode.Immediate, RenderRasterizerMode.Default, null);
        graphics.ClearClipRect();
        graphics.DrawMode = DrawMode.Normal;
        graphics.DrawImage(image, 0, 0);
        driver.EndFrame();
        driver.GetImageData(target, restored);
        if (restored[14] != green || restored.Take(14).Any(p => p != red)) throw new Exception("Draw after Reset.");
        driver.Present();
        Console.WriteLine($"D3D8 partial uploads, clipping, blend, Reset and Present PASS, packed={packed}");
    }
}
#endif
