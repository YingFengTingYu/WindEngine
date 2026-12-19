#if MACOS || IOS || METAL
using WindEngine.Graphics.Rendering;

internal static class MetalLegacyReadback
{
    public static void Run(GraphicsHost host, Action<RenderContext> checkEffects)
    {
        (uint Version, bool Metal4) Uncapped()
        {
            using var driver = host.CreateDriver();
            if (driver.TimingStatsEnabled) throw new InvalidOperationException("Unexpected timing collection.");
            return (driver.ShaderApiVersion, driver.UsesMetal4);
        }
        var original = Uncapped();
        (string Language, uint Version)[] profiles =
        [
#if IOS
            ("1.0", 100),
#endif
            ("1.1", 110), ("1.2", 120), ("2.0", 200)
        ];
        foreach (var (language, version) in profiles)
        {
            var driver = host.CreateDriver(version, timingSampleFrames: 2);
            using var context = new RenderContext(driver);
            var caps = context.Capabilities;
            Console.WriteLine($"Metal MSL {language}, shader API {driver.RenderDevice.RenderEffectApiVersion}");
            if (!driver.TimingStatsEnabled || driver.RenderDevice.RenderEffectApiVersion != version || caps.Pipeline.FixedFunction ||
                !caps.Pipeline.ProgrammableShaders || !caps.Mesh.StaticMesh || !caps.Mesh.DynamicMesh)
                throw new InvalidOperationException("Incorrect Metal timing, shader or mesh profile.");

#if IOS
            if (ObjCRuntime.Runtime.Arch == ObjCRuntime.Arch.SIMULATOR &&
                caps.QueryTextureFormat("rgb565", 8, 8, 4) != new AssetTextureSupport(FeatureSupport.Emulated, "rgba8888", 4))
                throw new InvalidOperationException("Expected the simulator to convert packed pixels to RGBA.");
#endif
            if (version == 200)
            {
                checkEffects(context);
                ComputeReadback.Run(context);
                continue;
            }

            if (!caps.Pipeline.RenderEffects || caps.Compute || caps.Targets.MaxColorTargets != 1 ||
                caps.Targets.Msaa4x != FeatureSupport.Unsupported || caps.Geometry.Instancing != FeatureSupport.Emulated ||
                caps.Mesh.Skinning != FeatureSupport.Emulated || caps.Textures.MaxSize != 8192 ||
                !caps.QueryTexture(8192, 1).Available || caps.QueryTexture(1, 8193, TextureUsage.RenderTarget).Available ||
                caps.QueryTextureFormat("rgba8888", 5, 3, 3) != new AssetTextureSupport(FeatureSupport.Native, "rgba8888", 3))
                throw new InvalidOperationException("Incorrect MSL 1.x limits.");

            try
            {
                using var oversized = driver.CreateImage(8193, 1);
                throw new InvalidOperationException("Metal accepted an oversized image.");
            }
            catch (NotSupportedException) { }
            LegacyReadback.VerifyDrawing(context);
            checkEffects(context);
            MultisampleReadback.Run(context, expectFallback: true);
        }
        if (Uncapped() != original) throw new InvalidOperationException("A previous Metal driver changed the default profile.");
        Console.WriteLine("Metal driver options isolated: PASS");
    }
}
#endif
