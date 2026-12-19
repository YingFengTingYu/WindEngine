using WindEngine;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Gnm;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Numerics;

internal static class Program
{
    static int Main()
    {
        try
        {
            Run();
            Console.WriteLine("GNM scene PASS");
            return 0;
        }
        catch (Exception error)
        {
            Console.WriteLine($"GNM scene FAIL {error}");
            return 1;
        }
    }

    static void Require(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
    }

    static void Reject<T>(Action operation) where T : Exception
    {
        try { operation(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    static void Run()
    {
        using var driver = new GnmGraphicsDriver();
        using var context = new RenderContext(driver);
        var (total, largest) = driver.GetDirectMemoryInfo();
        Require(total > 0 && largest is > 0 && largest <= total && largest % 16384 == 0, "Direct memory range");
        var memory = context.Memory;
        memory.RefreshDeviceMemory();
        Require(memory.AutomaticBudgetSource is GraphicsBudgetSource.SharedMemory or GraphicsBudgetSource.AvailableMemory
            && memory.AutomaticBudgetBytes > 0 && memory.AutomaticBudgetBytes <= total / 4, "Direct memory budget");
        memory.BudgetBytes = 65536;
        memory.RefreshDeviceMemory();
        Require(memory.BudgetBytes == 65536 && memory.HasBudgetOverride, "Budget override");
        memory.BudgetBytes = 0;
        Require(memory.BudgetBytes == memory.AutomaticBudgetBytes && !memory.HasBudgetOverride, "Restore automatic budget");
        Console.WriteLine("GNM direct memory OK");
        Require(context.Capabilities.Targets.Msaa4x == FeatureSupport.Limited, "Scene capability");
        Require(context.Capabilities.Mesh is { StaticMesh: true, DynamicMesh: true }, "Mesh capability");
        long start = context.Memory.RenderTargetBytes;
        long buffers = context.Memory.BufferBytes;
        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        foreach (var (w, h) in new[] { (41, 27), (23, 19), (257, 131) })
        {
            Scene(driver, context, w, h);
            Require(context.Memory.RenderTargetBytes == start, "Released scene");
        }
        foreach (var msaa in new[] { false, true })
        {
            Depth(driver, context, msaa);
            Require(start == context.Memory.RenderTargetBytes && buffers == context.Memory.BufferBytes, "Released mesh");
        }
        driver.EndFrame();
    }

    static void Scene(GnmGraphicsDriver driver, RenderContext context, int w, int h)
    {
        long initial = context.Memory.RenderTargetBytes;
        using var single = driver.CreateRenderTarget(w, h);
        using var output = driver.CreateRenderTarget(w, h);
        long before = context.Memory.RenderTargetBytes;
        using var scene = context.CreateSceneRenderTarget(w, h, enableMsaa: true);
        Require(scene.RequestedSampleCount == 4 && scene.ActualSampleCount == 4 && single.ActualSampleCount == 1, "MSAA count");
        int storage = ((w + 127) & ~127) * ((h + 63) & ~63) * 4;
        Require(before > initial && context.Memory.RenderTargetBytes - before == storage * 5, "MSAA storage");
        Console.WriteLine($"GNM scene {w}x{h} storage={storage}");
        Reject<NotSupportedException>(() => scene.Lock(new Rect(0, 0, 1, 1)));
        Reject<NotSupportedException>(() => driver.SetImageData(scene, new int[w * h]));
        var device = driver.RenderDevice;
        void Triangle(DeviceImage dst, bool mirror)
        {
            device.BindTargets(new RenderTargetBinding(dst));
            device.Clear(Color.Black);
            int X(int x) => mirror ? w - 1 - x : x;
            var t = new TriangleVertices[1];
            t[0][0] = new(X(1), 1, 0, 0);
            t[0][1] = new(X(w - 2), 3, 0, 0);
            t[0][2] = new(X(3), h - 2, 0, 0);
            device.BltTriangles(null, t, 1, new FRect(0, 0, w, h), Color.White, -1, 0, 0, false);
        }

        Triangle(single, false);
        Triangle(scene, false);
        var baseline = new int[w * h];
        var resolved = new int[w * h];
        driver.GetImageData(scene, resolved);
        driver.GetImageData(single, baseline);
        int Partial(int[] pixels) => pixels.Count(pixel => (uint)pixel is not (0xff000000 or 0xffffffff));
        int regular = Partial(baseline), partial = Partial(resolved);
        Console.WriteLine($"GNM scene {w}x{h} partial={regular}/{partial} center={resolved[w * 6 + 6]:x8} last={resolved[^1]:x8}");
        Require(regular == 0 && partial >= h && resolved[w * 6 + 6] == -1 && (uint)resolved[^1] == 0xff000000, "MSAA coverage");

        Triangle(scene, true);
        device.BindTargets(new RenderTargetBinding(output));
        Span<TriVertex> vertices = stackalloc TriVertex[4]
            { new(0, 0, 0, 0), new(w, 0, 1, 0), new(0, h, 0, 1), new(w, h, 1, 1) };
        device.BltTexturedQuad(scene, vertices, new FRect(0, 0, w, h), Color.White, -1, 0, 0, false);
        driver.GetImageData(output, baseline);
        driver.GetImageData(scene, resolved);
        int left = h / 2 * w + 3, right = h / 2 * w + w - 5;
        Console.WriteLine($"GNM scene {w}x{h} mirror={resolved[left]:x8}/{resolved[right]:x8} sample={baseline[left]:x8}/{baseline[right]:x8}");
        Require((uint)resolved[left] == 0xff000000 && resolved[right] == -1, "Stale resolve");
        Require(baseline.AsSpan().SequenceEqual(resolved), "Readback and sampling diverged");
        device.BindTargets(RenderTargetBinding.Screen);
    }

    static void Depth(GnmGraphicsDriver driver, RenderContext context, bool msaa)
    {
        using var dst = context.CreateSceneRenderTarget(64, 64, enableMsaa: msaa);
        int samples = dst.ActualSampleCount;
        var device = driver.RenderDevice;
        device.BindTargets(new RenderTargetBinding(dst));
        device.Clear(Color.Black);
        var pixels = new int[64 * 64];
        int Center()
        {
            driver.GetImageData(dst, pixels);
            return pixels[32 * 64 + 32];
        }
        MeshVertex3D[] vertices =
        [
            new(new(-.9f, -.9f, .5f), default, default, Vector4.One),
            new(new(.9f, -.9f, .5f), default, default, Vector4.One),
            new(new(0, .9f, .5f), default, default, Vector4.One)
        ];
        using var mesh = driver.CreateDynamicMesh(vertices, [0, 1, 2]);
        Reject<ArgumentOutOfRangeException>(() => driver.CreateMesh(vertices, [0, 1, 3]));
        Reject<ArgumentException>(() => driver.UpdateMeshVertices(mesh, vertices[..2]));
        Reject<ArgumentException>(() => driver.DrawMesh(mesh, Matrix4x4.Identity, dst, Vector4.One));
        Reject<ArgumentOutOfRangeException>(() => driver.ClearDepth(float.NaN));

        driver.ClearDepth();
        driver.DrawMesh(mesh, Matrix4x4.CreateTranslation(0, 0, -.2f), null, new(1, 0, 0, 1));
        driver.DrawMesh(mesh, Matrix4x4.CreateTranslation(0, 0, .2f), null, new(0, 1, 0, 1));
        int opaque = Center();
        Console.WriteLine($"GNM depth {samples}x opaque={opaque:x8} corner={pixels[0]:x8}");
        Require((uint)opaque == 0xff0000ff && (uint)pixels[0] == 0xff000000, "Depth occlusion");

        driver.ClearDepth(.25f);
        driver.DrawMesh(mesh, Matrix4x4.CreateTranslation(0, 0, .2f), null, new(0, 1, 0, 1));
        driver.DrawMesh(mesh, Matrix4x4.CreateTranslation(0, 0, -.4f), null, new(0, 1, 0, .25f), .5f);
        driver.DrawMesh(mesh, Matrix4x4.CreateTranslation(0, 0, -.3f), null, new(0, 0, 1, .5f), MeshMaterial3D.Blended);
        int mixed = Center();
        Console.WriteLine($"GNM depth {samples}x blend={mixed:x8}");
        Require((mixed & 0xff00ff00) == 0xff000000 && Math.Abs((byte)mixed - 128) <= 1 &&
            Math.Abs((byte)(mixed >> 16) - 128) <= 1, "Blended depth");

        driver.DrawMesh(mesh, Matrix4x4.CreateTranslation(0, 0, -.275f), null, new(0, 1, 0, 1));
        for (int i = 0; i < vertices.Length; ++i)
            vertices[i] = new(vertices[i].Position + new System.Numerics.Vector3(3, 0, 0), default, default, Vector4.One);
        driver.UpdateMeshVertices(mesh, vertices);
        driver.DrawMesh(mesh, Matrix4x4.CreateTranslation(0, 0, -.49f), null, new(0, 0, 1, 1));
        mesh.Dispose();
        Reject<ObjectDisposedException>(() => driver.DrawMesh(mesh, Matrix4x4.Identity, null, Vector4.One));
        int last = Center();
        Console.WriteLine($"GNM depth {samples}x after-update={last:x8}");
        Require((uint)last == 0xff00ff00, "Dynamic vertices or blended depth write");

        using var atlas = driver.CreateImage(4, 2);
        int[] data = Enumerable.Repeat(unchecked((int)0xffff0000), 8).ToArray();
        data[1] = unchecked((int)0xff0000ff);
        driver.SetImageData(atlas, data);
        using var tile = driver.CreateImage(atlas, 1, 0, 2, 1);
        for (int i = 0; i < vertices.Length; ++i)
            vertices[i] = new(vertices[i].Position - new System.Numerics.Vector3(3, 0, 0), new(0, 1, 0), new(1, -1), Vector4.One);
        using var fixedMesh = driver.CreateMesh(vertices, [2, 1, 0]);
        Reject<ArgumentException>(() => driver.UpdateMeshVertices(fixedMesh, vertices));
        driver.ClearDepth();
        driver.DrawMesh(fixedMesh, Matrix4x4.Identity, tile, Vector4.One);
        int unlit = Center();
        // Prepared LitMesh3D passes fog RGB in the normal fields and encodes the tint alpha as -1 - alpha.
        driver.DrawMesh(fixedMesh, Matrix4x4.Identity, tile, new(1, 1, 1, -2));
        int fog = Center();
        Console.WriteLine($"GNM static {samples}x atlas={unlit:x8} fog={fog:x8}");
        Require((uint)unlit == 0xff0000ff && (uint)fog == 0xff00ffff, "Atlas bleed or prepared mesh color");
        device.BindTargets(RenderTargetBinding.Screen);
    }
}
