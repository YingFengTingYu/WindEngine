using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Numerics;
using System.Runtime.InteropServices;
using WindEngine;

internal static class MultisampleReadback
{
    private const uint Black = 0xff000000;
    private const uint White = 0xffffffff;

    public static void Run(RenderContext context, bool expectFallback)
    {
        CheckSize(context, 41, 27, expectFallback);
        CheckSize(context, 23, 19, expectFallback);
    }

    private static void CheckSize(RenderContext context, int width, int height, bool expectFallback)
    {
        var driver = context.GraphicsDriver;
        long initialBytes = context.Memory.RenderTargetBytes;
        using var single = context.CreateSceneRenderTarget(width, height);
        using var scene = context.CreateSceneRenderTarget(width, height, enableMsaa: true);
        using var output = driver.CreateRenderTarget(width, height);
        if (single.RequestedSampleCount != 1 || single.ActualSampleCount != 1 ||
            scene.RequestedSampleCount != 4 || scene.ActualSampleCount != (expectFallback ? 1 : 4) ||
            output.ActualSampleCount != 1)
            throw new InvalidOperationException($"Unexpected scene sample counts: {single.ActualSampleCount}/{scene.RequestedSampleCount}/{scene.ActualSampleCount}/{output.ActualSampleCount}.");

        int colorSurfaces = 3 + (scene.ActualSampleCount > 1 ? scene.ActualSampleCount : 0);
        var size = context.Capabilities.QueryTexture(width, height, TextureUsage.RenderTarget);
        if (context.Memory.RenderTargetBytes != initialBytes + (long)size.Width * size.Height * 4 * colorSurfaces)
            throw new Exception("Render target or MSAA color storage accounting mismatch.");

        using var baselineScope = context.BorrowGraphics(single);
        using var sceneScope = context.BorrowGraphics(scene);
        using var outputScope = context.BorrowGraphics(output);
        DrawingContext baseline = baselineScope.Graphics;
        DrawingContext drawing = sceneScope.Graphics;
        DrawingContext composite = outputScope.Graphics;
        Point[] triangle = [new(1, 1), new(width - 2, 3), new(3, height - 2)];
        int[] baselinePixels = new int[width * height];
        int[] resolved = new int[width * height];
        int[] sampled = new int[width * height];
        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        DrawTriangle(baseline, triangle);
        DrawTriangle(drawing, triangle);
        driver.GetImageData(scene, resolved);
        driver.GetImageData(single, baselinePixels);

        int partialBaseline = CountPartial(baselinePixels);
        int partialResolved = CountPartial(resolved);
        if ((uint)resolved[6 * width + 6] != White || (uint)resolved[^1] != Black ||
            partialBaseline != 0 || (expectFallback ? partialResolved != 0 : partialResolved < height))
            throw new InvalidOperationException($"Unexpected triangle coverage: 1× {partialBaseline}, resolved {partialResolved}, center 0x{resolved[6 * width + 6]:X8}, corner 0x{resolved[^1]:X8}.");

        // Change coverage after the in-frame read. Sampling must pick up the new resolve.
        Point[] mirrored = triangle.Select(point => new Point(width - 1 - point.X, point.Y)).ToArray();
        DrawTriangle(drawing, mirrored);
        composite.Clear(Color.Black);
        composite.DrawImage(scene, 0, 0);
        driver.EndFrame();
        driver.GetImageData(output, sampled);
        if (sampled.AsSpan().SequenceEqual(resolved))
            throw new InvalidOperationException("Sampling after the target switch returned the earlier resolve.");
        driver.GetImageData(scene, resolved);
        for (int i = 0; i < sampled.Length; i++)
        {
            if (sampled[i] != resolved[i])
                throw new InvalidOperationException($"Resolved texture sampling differed at pixel {i}: {resolved[i]:X8}/{sampled[i]:X8}.");
        }

        if (driver is IStaticMeshDevice meshDevice)
            CheckDepth(drawing, scene, meshDevice, driver, resolved);
        Console.WriteLine($"{driver.RenderDevice.RenderEffectBackend}, {width}×{height}, requested {scene.RequestedSampleCount}×, actual {scene.ActualSampleCount}×: PASS (partial pixels {partialBaseline}/{partialResolved}, sample/readback identical)");
    }

    private static void DrawTriangle(DrawingContext graphics, Point[] points)
    {
        graphics.Clear(Color.Black);
        graphics.SetColor(Color.White);
        graphics.PolyFill(points, points.Length, true);
    }

    private static int CountPartial(int[] pixels) => pixels.Count(p => (uint)p != Black && (uint)p != White);

    private static void CheckDepth(DrawingContext drawing, DeviceImage scene, IStaticMeshDevice meshes, IGraphicsDriver driver, int[] pixels)
    {
        float[] positions = [-.85f, -.65f, .5f, .85f, -.65f, .5f, -.1f, .85f, .5f];
        using var mesh = VertexGeometry.Upload(meshes, 3, [new(MemoryMarshal.AsBytes(positions.AsSpan()).ToArray(), 12)],
            [new(MeshAttribute.Position, VertexFormat3D.Float3, 0, 0)], [0, 1, 2]);
        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        drawing.Clear(Color.Black);
        meshes.ClearDepth();
        meshes.DrawMesh(mesh, Matrix4x4.CreateTranslation(0, 0, -.2f), new(null, new(1, 0, 0, 1)));
        meshes.DrawMesh(mesh, Matrix4x4.CreateTranslation(0, 0, .2f), new(null, new(0, 1, 0, 1)));
        driver.EndFrame();
        driver.GetImageData(scene, pixels);
        uint center = (uint)pixels[scene.Height / 2 * scene.Width + scene.Width / 2];
        if (center != 0xff0000ff)
            throw new InvalidOperationException($"Depth did not occlude the far triangle: {center:X8}.");
    }
}
