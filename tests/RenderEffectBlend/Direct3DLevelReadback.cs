#if WINDOWS
using System.Numerics;
using WindEngine;
using WindEngine.Graphics.Direct3D10;
using WindEngine.Graphics.Direct3D11;
using WindEngine.Graphics.Direct3D12;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;

internal static class Direct3DLevelReadback
{
    public static void Run(GraphicsHost host, string backend, string[] args, Action<RenderContext> runChecks)
    {
        string[] levels = backend switch
        {
            "Direct3D10" => ["9.1", "9.2", "9.3", "10.0", "10.1"],
            "Direct3D11" => ["9.1", "9.2", "9.3", "10.0", "10.1", "11.0", "11.1", "12.0", "12.1"],
            _ => ["11.0", "11.1", "12.0", "12.1", "12.2"]
        };
        if (args.Contains("--fl9")) levels = levels.Where(l => l.StartsWith("9.")).ToArray();
        if (args.FirstOrDefault(a => a.StartsWith("--level=")) is { } choice)
            levels = levels.Where(l => l == choice[8..].Replace('_', '.')).ToArray();
        if (levels.Length == 0) throw new ArgumentException("Invalid test level for " + backend);
        string prefix = "WINDENGINE_D3D" + backend[^2..];
        string min = prefix + "_MIN_FEATURE_LEVEL", max = prefix + "_MAX_FEATURE_LEVEL";
        string previousMin = Environment.GetEnvironmentVariable(min), previousMax = Environment.GetEnvironmentVariable(max);
        string maximumD3D12 = null;
        string mode = args.Contains("--warp") ? "WARP" : "hardware";
        try
        {
            foreach (var level in levels)
            {
                Environment.SetEnvironmentVariable(min, level);
                Environment.SetEnvironmentVariable(max, level);
                Console.WriteLine($"{backend} {mode} requesting FL {level}");
                IGraphicsDriver createdDriver;
                try { createdDriver = host.CreateDriver(); }
                catch (System.Runtime.InteropServices.COMException error) when (
                    error.HResult == unchecked((int)0x887A0004) && maximumD3D12 != null &&
                    Version.Parse(level) > Version.Parse(maximumD3D12))
                {
                    // In a sweep only, a previous probe established the real adapter limit.
                    // Explicit --level= requests and other failures must always fail the test.
                    Console.WriteLine($"{backend} {mode} FL {level} UNSUPPORTED (maximum {maximumD3D12})");
                    continue;
                }
                using var context = new RenderContext(createdDriver);
                if (createdDriver is D3D12GraphicsDriver d12) maximumD3D12 = d12.MaximumFeatureLevel;
                var driver = context.GraphicsDriver;
                string created = driver switch
                {
                    D3D10GraphicsDriver ten => ten.SelectedFeatureLevel,
                    D3D11GraphicsDriver eleven => eleven.SelectedFeatureLevel,
                    D3D12GraphicsDriver twelve => twelve.SelectedFeatureLevel,
                    _ => throw new InvalidOperationException("Wrong driver")
                };
                if (created != level) throw new InvalidOperationException($"Requested {level} but got {created}.");
                string detail = driver switch
                {
                    D3D10GraphicsDriver ten => ten.UsesDevice1 ? "ID3D10Device1" : "ID3D10Device",
                    D3D12GraphicsDriver twelve => $"maximum {twelve.MaximumFeatureLevel}, SM {twelve.ShaderModel:X}",
                    _ => "ID3D11Device"
                };
                if (driver is D3D10GraphicsDriver tenDriver &&
                    Environment.GetEnvironmentVariable("WINDENGINE_D3D10_RUNTIME") == "10.0" && tenDriver.UsesDevice1)
                    throw new Exception("Did not use the original 10.0 runtime.");
                int version = int.Parse(level.Replace(".", "")) * 10;
                var caps = context.Capabilities;
                bool compute = driver switch
                {
                    D3D12GraphicsDriver twelve => twelve.ShaderModel >= 0x60,
                    D3D11GraphicsDriver => version >= 1100,
                    _ => false
                };
                int side = version switch { < 930 => 2048, 930 => 4096, < 1100 => 8192, _ => 16384 };
                int targets = version switch { < 930 => 1, 930 => 4, _ => 8 };
                Console.WriteLine($"Selected {created} ({detail}), device {caps.Device.Features}, compute {caps.Compute}");
                if (context.RenderDevice.RenderEffectApiVersion != (driver is D3D12GraphicsDriver ? 1200 : version) ||
                    !caps.Pipeline.ProgrammableShaders || !caps.Pipeline.RenderEffects || caps.Compute != compute ||
                    !caps.Device.IsKnown(GraphicsFeature.GeometryShader | GraphicsFeature.Tessellation | GraphicsFeature.ComputeShader) ||
                    caps.Device.Supports(GraphicsFeature.GeometryShader) != (version >= 1000) ||
                    caps.Device.Supports(GraphicsFeature.Tessellation) != (version >= 1100) ||
                    version >= 1100 && !caps.Device.Supports(GraphicsFeature.ComputeShader) ||
                    (version < 1000 || driver is D3D10GraphicsDriver) && caps.Device.Supports(GraphicsFeature.ComputeShader) ||
                    !caps.Mesh.StaticMesh || !caps.Mesh.DynamicMesh ||
                    (caps.Mesh.Skinning == FeatureSupport.Emulated) != (version < 1000) ||
                    (caps.Geometry.Instancing == FeatureSupport.Emulated) != (version < 1000) ||
                    caps.Textures.MaxSize != side || caps.Targets.MaxColorTargets != targets ||
                    caps.QueryTexture(side + 1, 1).Available || !caps.QueryTexture(side, side).Available ||
                    caps.QueryTextureFormat("rgba8888", side + 1, 1).Support != FeatureSupport.Unsupported)
                    throw new InvalidOperationException("Incorrect Direct3D capabilities.");
                if (caps.Textures.Npot == FeatureSupport.Limited && caps.QueryTextureFormat("rgba8888", 5, 3, 3).Levels != 1)
                    throw new InvalidOperationException("Conditional NPOT texture retained its mip chain.");
                if (version < 1000) LegacyReadback.VerifyDrawing(context);
                runChecks(context);
                if (version == 910) CheckWideMesh(context, driver);
                CheckEffectQueries(context);
                if (compute) ComputeReadback.Run(context);
                switch (driver)
                {
                    case D3D10GraphicsDriver ten: ten.Present(); break;
                    case D3D11GraphicsDriver eleven: eleven.Present(); break;
                    case D3D12GraphicsDriver twelve: twelve.Present(); break;
                }
                Console.WriteLine($"{backend} FL {level} PASS");
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(min, previousMin);
            Environment.SetEnvironmentVariable(max, previousMax);
        }
    }

    private static void CheckEffectQueries(RenderContext context)
    {
        using var stream = typeof(Direct3DLevelReadback).Assembly.GetManifestResourceStream("TwoTargets.windfx");
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        var input = WindFxDocument.Read(bytes.ToArray());
        var shaders = input.Techniques.Single(t => t.Name == "Default").Passes.Single().Shaders;
        WindFxPass Only(string profile) => new()
        {
            Name = "Probe",
            Shaders = shaders.Where(s => s.Profile == profile && s.Backend.StartsWith("d3d")).ToArray()
        };
        var sm4 = Only("sm_4_0");
        var sm5 = Only("sm_5_0");
        var sm6 = Only("sm_6_0");
        var level93 = Only("sm_4_0_level_9_3");
        if (new[] { sm4, sm5, sm6, level93 }.Any(pass => pass.Shaders.Count != 2))
            throw new Exception("Missing compiled Direct3D probe shaders.");
        var invalid = new WindFxPass
        {
            Name = "Incomplete",
            Shaders = [new WindFxShader
            {
                Stage = WindFxShaderStage.Vertex, Backend = context.RenderDevice.RenderEffectBackend,
                Profile = "sm_4_0", Format = "dxbc", EntryPoint = "VSMain", CodeKind = WindFxShaderCodeKind.Binary,
                Data = new byte[] { 1, 2, 3 }
            }]
        };
        var doc = new WindFxDocument
        {
            Name = "TechniqueProbe",
            Techniques =
            [
                new() { Name = "Default", Passes = [invalid], Fallback = "Next" },
                new() { Name = "Next", Passes = [invalid], Fallback = "Basic" },
                new() { Name = "Basic", Passes = [new WindFxPass { Name = "Fixed" }] },
                new() { Name = "Level93", Passes = [level93] },
                new() { Name = "SM4", Passes = [sm4] },
                new() { Name = "SM5", Passes = [sm5] },
                new() { Name = "SM6", Passes = [sm6] },
                new() { Name = "CycleA", Passes = [invalid], Fallback = "CycleB" },
                new() { Name = "CycleB", Passes = [invalid], Fallback = "CycleA" }
            ]
        };
        using var definition = new RenderEffectDefinition();
        if (!definition.LoadFromMemory(WindFxDocument.Write(doc))) throw new InvalidDataException(definition.LastError);
        var effect = context.RenderDevice.GetEffect(definition);
        uint version = context.RenderDevice.RenderEffectApiVersion;
        var twelve = context.GraphicsDriver as D3D12GraphicsDriver;
        if (!effect.IsSupported || effect.IsTechniqueSupported("Default") ||
            !effect.TryResolveTechnique("DEFAULT", out string name) || name != "Basic" ||
            effect.IsTechniqueSupported("Level93") != (twelve == null && version >= 930) ||
            effect.IsTechniqueSupported("SM4") != (twelve == null && version >= 1000) ||
            effect.IsTechniqueSupported("SM5") != (version >= 1100) ||
            effect.IsTechniqueSupported("SM6") != (twelve?.ShaderModel >= 0x60) ||
            effect.TryResolveTechnique("CycleA", out _) || effect.TryResolveTechnique("Missing", out _) ||
            effect.GetCurrentTechniqueName() != "Basic")
            throw new Exception("Incorrect shader selection, technique support or fallback.");
        effect.SetCurrentTechnique("Next", checkValid: false);
        if (effect.IsSupported) throw new Exception("Invalid technique reported supported.");
        effect.SetCurrentTechnique("Default");
        if (!effect.IsSupported || effect.GetCurrentTechniqueName() != name)
            throw new Exception("Technique selection disagrees with query.");
    }

    private static void CheckWideMesh(RenderContext context, IGraphicsDriver driver)
    {
        var meshes = (IDynamicMeshDevice)driver;
        // Only the last triangle is visible. It starts a second draw and uses an index above 16 bits.
        var vertices = new MeshVertex3D[65537];
        vertices[1] = new(new(-1, -1, .5f), default, default, Vector4.One);
        vertices[2] = new(new(1, -1, .5f), default, default, Vector4.One);
        vertices[65536] = new(new(0, 1, .5f), default, default, Vector4.One);
        var indices = new uint[65536 * 3];
        indices[^3] = 1;
        indices[^2] = 2;
        indices[^1] = 65536;
        using var mesh = meshes.CreateMesh(vertices, indices);
        using var dynamicMesh = meshes.CreateDynamicMesh(vertices, indices);
        using var target = driver.CreateRenderTarget(16, 16);
        using var scope = context.BorrowGraphics(target);
        var graphics = scope.Graphics;
        Check(mesh, 0xffffffff);
        Check(dynamicMesh, 0xffffffff);
        vertices[65536] = new(new(0, -1, .5f), default, default, Vector4.One);
        meshes.UpdateMeshVertices(dynamicMesh, vertices);
        Check(dynamicMesh, 0xff000000);

        void Check(IStaticMesh geometry, uint expected)
        {
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            graphics.Clear(Color.Black);
            meshes.ClearDepth();
            meshes.DrawMesh(geometry, Matrix4x4.Identity, null, Vector4.One);
            driver.EndFrame();
            var pixels = new int[16 * 16];
            driver.GetImageData(target, pixels);
            if ((uint)pixels[136] != expected) throw new Exception("FL 9.1 wide mesh readback mismatch.");
        }
    }
}
#endif
