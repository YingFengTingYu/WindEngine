using System.Numerics;
using WindEngine;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Gnm;
using WindEngine.Graphics.Rendering;

internal static class Program
{
    private static readonly uint[] Indices = [0, 1, 2, 1, 3, 2];

    private static MeshVertex3D[] Square() =>
    [
        new(new(-2, -2, .5f), default, default, Vector4.One),
        new(new( 2, -2, .5f), default, default, Vector4.One),
        new(new(-2,  2, .5f), default, default, Vector4.One),
        new(new( 2,  2, .5f), default, default, Vector4.One)
    ];

    private static Matrix4x4 Projection(int width, int height) =>
        Matrix4x4.CreateScale(2f / width, -2f / height, 1) * Matrix4x4.CreateTranslation(-1, 1, 0);

    private static void Require(bool condition, string check)
    {
        if (!condition) throw new InvalidOperationException(check);
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private static int Main()
    {
        try
        {
            using var driver = new GnmGraphicsDriver();
            using var context = new RenderContext(driver);
            Require(context.Capabilities.Mesh is { Skinning: FeatureSupport.Native, MaxSkinJoints: 256 }, "GPU skinning");
            Require(context.Capabilities.Geometry is { Instancing: FeatureSupport.Native, MaxInstancesPerDraw: 256 },
                "Instancing");
            long targets = context.Memory.RenderTargetBytes, buffers = context.Memory.BufferBytes;
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            foreach (int samples in new[] { 1, 4 })
            {
                Skin(context, driver, samples);
                Instances(context, driver, samples);
                Require(targets == context.Memory.RenderTargetBytes && buffers == context.Memory.BufferBytes,
                    "Mesh or target storage leaked");
            }
            driver.EndFrame();
            Console.WriteLine("GNM skin PASS");
            return 0;
        }
        catch (Exception error)
        {
            Console.WriteLine($"GNM skin FAIL {error}");
            return 1;
        }
    }

    private static void Skin(RenderContext context, ISkinnedMeshDevice device, int samples)
    {
        const int w = 128, h = 64;
        var driver = context.GraphicsDriver;
        using var dst = context.CreateSceneRenderTarget(w, h, samples == 4);
        Require(dst.ActualSampleCount == samples, "Skin target sample count");
        using var scope = context.BorrowGraphics(dst);
        scope.Graphics.Clear(Color.Black);
        device.ClearDepth();
        var vp = Projection(w, h);
        var vertices = Square();
        // Equivalent deformations to the native probe, with a different
        // palette index order on each corner to catch cross-vertex reuse.
        MeshSkinWeights[] weights =
        [
            new(3, 29, 142, 255, new(.125f, .125f, .375f, .375f)),
            new(255, 142, 29, 3, new(.375f, .125f, .125f, .375f)),
            new(29, 255, 3, 142, new(.375f, .125f, .125f, .375f)),
            new(142, 255, 29, 3, new(.125f, .125f, .375f, .375f))
        ];
        Reject<ArgumentOutOfRangeException>(() => device.CreateSkinnedMesh(vertices, Indices, weights, 257));
        Reject<ArgumentException>(() => device.CreateSkinnedMesh(vertices, Indices, weights, 255));
        Reject<ArgumentException>(() => device.CreateSkinnedMesh(vertices, Indices, weights[..3], 256));
        var invalid = weights.ToArray();
        invalid[0] = new(0, 0, 0, 256, Vector4.UnitX);
        Reject<ArgumentException>(() => device.CreateSkinnedMesh(vertices, Indices, invalid, 256));
        invalid[0] = new(0, 0, 0, 0, new(float.NaN, 1, 0, 0));
        Reject<ArgumentException>(() => device.CreateSkinnedMesh(vertices, Indices, invalid, 256));

        long before = context.Memory.BufferBytes;
        using var mesh = device.CreateSkinnedMesh(vertices, Indices, weights, 256);
        Require(context.Memory.BufferBytes == before + 4 * (48 + 24) + 6 * sizeof(uint), "Skin memory accounting");
        using var plain = device.CreateMesh(vertices, Indices);
        Array.Clear(vertices);
        Array.Clear(weights);
        var palette = new Matrix4x4[256];
        Reject<ArgumentException>(() => device.DrawMesh(mesh, vp, null, Vector4.One));
        Reject<ArgumentException>(() => device.DrawInstances(mesh, [vp], vp, null, Vector4.One));
        Reject<ArgumentException>(() => device.DrawSkinnedMesh(plain, palette, vp, null, Vector4.One));
        Reject<ArgumentException>(() => device.DrawSkinnedMesh(mesh, [], vp, null, Vector4.One));
        Reject<ArgumentException>(() => device.DrawSkinnedMesh(mesh, palette[..255], vp, null, Vector4.One));
        Reject<ArgumentException>(() => device.DrawSkinnedMesh(mesh, palette, vp, dst, Vector4.One));
        Reject<ArgumentException>(() => ((IDynamicMeshDevice)device).UpdateMeshVertices(mesh, vertices));

        var expected = new int[w * h];
        Array.Fill(expected, unchecked((int)0xff000000));
        for (int n = 0; n < 32; ++n)
        {
            int x = 8 + 16 * (n % 8), y = 8 + 16 * (n / 8);
            bool turn = n % 2 == 1;
            var rotation = turn ? Matrix4x4.CreateRotationZ(MathF.PI / 2) : Matrix4x4.Identity;
            var basis = rotation * Matrix4x4.CreateScale(1.5f, 1, 1);
            Matrix4x4 Joint(int dx, int dy) => basis * Matrix4x4.CreateTranslation(
                x + (turn ? -dy : dx), y + (turn ? dx : dy), -.25f);
            palette[3] = Joint(16, 0);
            palette[29] = Joint(0, 16);
            palette[142] = Joint(-16, 0);
            palette[255] = Joint(0, -16);
            int bits = 1 + n % 7;
            var tint = new Vector4(bits & 1, bits >> 1 & 1, bits >> 2 & 1, 1);
            device.DrawSkinnedMesh(mesh, palette, vp, null, tint);
            // The bind square expands by 4 pixels on each side from the
            // opposing joint pairs, in addition to the 1.5x horizontal scale.
            int color = unchecked((int)0xff000000) | ((bits & 1) == 0 ? 0 : 255) |
                ((bits & 2) == 0 ? 0 : 0xff00) | ((bits & 4) == 0 ? 0 : 0xff0000);
            for (int row = y - 6; row < y + 6; ++row)
                expected.AsSpan(row * w + x - 7, 14).Fill(color);
        }
        Array.Clear(palette);
        device.DrawMesh(plain, Matrix4x4.CreateTranslation(8, 8, 0) * vp, null, Vector4.One);
        mesh.Dispose();
        Reject<ObjectDisposedException>(() => device.DrawSkinnedMesh(mesh, palette, vp, null, Vector4.One));

        var pixels = new int[w * h];
        driver.GetImageData(dst, pixels);
        int covered = 0, errors = 0;
        for (int i = 0; i < pixels.Length; ++i)
        {
            if ((uint)pixels[i] != 0xff000000) covered++;
            if (pixels[i] != expected[i]) errors++;
        }
        Console.WriteLine($"GNM skin {samples}x joints=256 draws=32 covered={covered} first={pixels[w * 8 + 8]:x8} last={pixels[w * 56 + 120]:x8} errors={errors}");
        Require(errors == 0 && covered == 5376, "Skinned palette snapshots or depth mismatch");
    }

    private static void Instances(RenderContext context, IStaticMeshDevice device, int samples)
    {
        const int w = 272, h = 256;
        using var dst = context.CreateSceneRenderTarget(w, h, samples == 4);
        Require(dst.ActualSampleCount == samples, "Instance target sample count");
        using var scope = context.BorrowGraphics(dst);
        scope.Graphics.Clear(Color.Black);
        device.ClearDepth();
        var vp = Projection(w, h);
        var dynamicDevice = (IDynamicMeshDevice)device;
        using var mesh = samples == 4 ? dynamicDevice.CreateDynamicMesh(Square(), Indices) : device.CreateMesh(Square(), Indices);
        var worlds = new Matrix4x4[257];
        Matrix4x4 World(int x, int y) => Matrix4x4.CreateScale(2, 3, 1) * Matrix4x4.CreateTranslation(x, y, 0);
        for (int i = 0; i < 256; ++i)
            worlds[i] = World(8 + 16 * (i % 16), 8 + 16 * (i / 16));
        worlds[256] = World(264, 8);
        // One public call must split into two hardware draws, 256 + 1.
        device.DrawInstances(mesh, worlds, vp, null, new(0, 1, 0, 1));
        Array.Clear(worlds);
        if (samples == 4)
        {
            // Editing vertices must retire pending instance data. Drawing a
            // collapsed quad with the new vertices must not overwrite green.
            dynamicDevice.UpdateMeshVertices(mesh, new MeshVertex3D[4]);
            device.DrawInstances(mesh, [World(8, 8), World(24, 8)], vp, null, Vector4.One);
            dynamicDevice.UpdateMeshVertices(mesh, Square());
        }
        device.DrawInstances(mesh, [World(264, 40), World(264, 56)], vp, null, new(0, 0, 1, 1));
        device.DrawMesh(mesh, World(264, 24) * vp, null, new(1, 0, 0, .5f), MeshMaterial3D.Blended);
        device.DrawInstances(mesh, [], vp, null, Vector4.One);
        mesh.Dispose();

        var pixels = new int[w * h];
        context.GraphicsDriver.GetImageData(dst, pixels);
        int errors = 0, green = 0;
        for (int y = 0; y < h; ++y)
            for (int x = 0; x < w; ++x)
            {
                uint actual = (uint)pixels[y * w + x];
                if (actual == 0xff00ff00) green++;
                bool inside = (x & 15) is >= 4 and < 12 && (y & 15) is >= 2 and < 14;
                uint expected = !inside ? 0xff000000 : x < 256 || y < 16 ? 0xff00ff00 :
                    y < 32 ? 0xff000080 : y < 64 ? 0xffff0000 : 0xff000000;
                if (actual != expected && !(expected == 0xff000080 && actual == 0xff00007f)) errors++;
            }
        Console.WriteLine($"GNM instances {samples}x green={green} last={pixels[w * 8 + 264]:x8} reset={pixels[w * 24 + 264]:x8} errors={errors}");
        Require(errors == 0 && green == 24672, "Instance addressing or instance count reset");
    }
}
