using WindEngine;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;

internal static class LegacyReadback
{
    public static void Run(RenderContext context)
    {
        var driver = context.GraphicsDriver;
        var caps = context.Capabilities;
        if (!caps.Pipeline.FixedFunction || caps.Pipeline.RenderEffects || caps.Mesh.StaticMesh)
            throw new Exception("Expected a fixed-function 2D device.");
        var layout = caps.QueryTexture(5, 3);
        if (driver.RenderDevice.RenderEffectBackend is "d3d9" or "d3d8" &&
            (layout != new TextureAllocation(FeatureSupport.Emulated, 8, 4) ||
             caps.Geometry.Submission != GeometrySubmission.UserPrimitives || caps.Geometry.MaxPrimitivesPerBatch != 1))
            throw new Exception("Direct3D compatibility limits were ignored.");
        VerifyDrawing(context);
    }

    public static void VerifyDrawing(RenderContext context)
    {
        var driver = context.GraphicsDriver;
        var caps = context.Capabilities;
        Console.WriteLine($"{driver.RenderDevice.RenderEffectBackend}: {caps.Geometry}, {caps.Textures}, {caps.Targets}");
        long textureBytes = context.Memory.TextureBytes;
        var layout = caps.QueryTexture(5, 3);
        using var image = driver.CreateImage(5, 3);
        if (context.Memory.TextureBytes - textureBytes != layout.Width * layout.Height * 4)
            throw new Exception("NPOT texture storage accounting mismatch.");
        int[] pattern = Enumerable.Range(0, 15).Select(i => unchecked((int)0xff000000) | i * 0x101010).ToArray();
        driver.SetImageData(image, pattern);
        int[] pixels = new int[15];
        driver.GetImageData(image, pixels);
        if (!pixels.SequenceEqual(pattern)) throw new Exception("NPOT upload readback mismatch.");
        using var target = caps.Targets.RenderToTexture ? context.CreateSceneRenderTarget(5, 3, true) : null;
        using var scope = context.BorrowGraphics(target);
        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        scope.Graphics.Clear(Color.Black);
        for (int i = 0; i < 12; i++) scope.Graphics.DrawImage(image, 0, 0);
        driver.EndFrame();
        driver.FlushDraws();
        if (target != null)
        {
            Console.WriteLine($"Scene samples {target.RequestedSampleCount} -> {target.ActualSampleCount}");
            driver.GetImageData(target, pixels);
            if (!pixels.SequenceEqual(pattern)) throw new Exception("NPOT sample mismatch: " + string.Join(",", pixels));
            using var second = driver.CreateRenderTarget(5, 3);
            using var copy = context.BorrowGraphics(second);
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            copy.Graphics.Clear(Color.Black);
            copy.Graphics.DrawImage(target, 0, 0);
            driver.EndFrame();
            driver.GetImageData(second, pixels);
            if (!pixels.SequenceEqual(pattern)) throw new Exception("Padded render target sample mismatch.");
        }
        Console.WriteLine("Legacy drawing PASS");
    }
}
