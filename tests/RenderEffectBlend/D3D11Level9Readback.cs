#if WINDOWS
using System.Numerics;
using WindEngine.Graphics.Direct3D11;
using WindEngine.Graphics.Drawing;
using WindEngine;
using WindEngine.Graphics.Rendering;

internal static class D3D11Level9Readback
{
    public static void Run(GraphicsHost host, Action<RenderContext> checkMeshes)
    {
        const string cap = "PVZ_D3D11_MAX_FEATURE_LEVEL";
        string previous = Environment.GetEnvironmentVariable(cap);
        try
        {
            foreach (var (level, version, side, targets) in new[] { ("9.1", 910, 2048, 1), ("9.2", 920, 2048, 1), ("9.3", 930, 4096, 4) })
            {
                Environment.SetEnvironmentVariable(cap, level);
                using var context = new RenderContext(host.CreateDriver());
                var driver = (D3D11GraphicsDriver)context.GraphicsDriver;
                var caps = context.Capabilities;
                Console.WriteLine($"Requested {level}, created {driver.SelectedFeatureLevel}");
                if (driver.SelectedFeatureLevel != level || context.RenderDevice.RenderEffectApiVersion != version ||
                    !caps.Pipeline.ProgrammableShaders || caps.Pipeline.RenderEffects || caps.Compute || !caps.Mesh.StaticMesh ||
                    caps.Mesh.Skinning != FeatureSupport.Emulated || caps.Geometry.Instancing != FeatureSupport.Emulated ||
                    caps.Textures.MaxSize != side || caps.Targets.MaxColorTargets != targets ||
                    caps.QueryTexture(side + 1, 1).Available || !caps.QueryTexture(side, side).Available ||
                    caps.QueryTextureFormat("rgba8888", side + 1, 1).Support != FeatureSupport.Unsupported)
                    throw new InvalidOperationException("Incorrect D3D11 downlevel capabilities.");
                if (caps.Textures.Npot == FeatureSupport.Limited && caps.QueryTextureFormat("rgba8888", 5, 3, 3).Levels != 1)
                    throw new InvalidOperationException("Conditional NPOT texture retained its mip chain.");
                LegacyReadback.VerifyDrawing(context);
                checkMeshes(context);
                if (version == 910) CheckWideMesh(context, driver);
                driver.Present();
            }
        }
        finally { Environment.SetEnvironmentVariable(cap, previous); }
    }

    private static void CheckWideMesh(RenderContext context, D3D11GraphicsDriver driver)
    {
        // Only the last triangle is visible. It starts a second draw and uses an index above 16 bits.
        var vertices = new MeshVertex3D[65537];
        vertices[1] = new(new(-1, -1, .5f), default, default, Vector4.One);
        vertices[2] = new(new(1, -1, .5f), default, default, Vector4.One);
        vertices[65536] = new(new(0, 1, .5f), default, default, Vector4.One);
        var indices = new uint[65536 * 3];
        indices[^3] = 1;
        indices[^2] = 2;
        indices[^1] = 65536;
        using var mesh = driver.CreateMesh(vertices, indices);
        using var dynamicMesh = driver.CreateDynamicMesh(vertices, indices);
        using var target = driver.CreateRenderTarget(16, 16);
        using var scope = context.BorrowGraphics(target);
        var graphics = scope.Graphics;
        Check(mesh, 0xffffffff);
        Check(dynamicMesh, 0xffffffff);
        vertices[65536] = new(new(0, -1, .5f), default, default, Vector4.One);
        driver.UpdateMeshVertices(dynamicMesh, vertices);
        Check(dynamicMesh, 0xff000000);

        void Check(IStaticMesh geometry, uint expected)
        {
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            graphics.Clear(Color.Black);
            driver.ClearDepth();
            driver.DrawMesh(geometry, Matrix4x4.Identity, null, Vector4.One);
            driver.EndFrame();
            var pixels = new int[16 * 16];
            driver.GetImageData(target, pixels);
            if ((uint)pixels[136] != expected) throw new Exception("FL 9.1 wide mesh readback mismatch.");
        }
    }
}
#endif
