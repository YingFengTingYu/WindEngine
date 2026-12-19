using WindEngine.Graphics.Rendering;

namespace WindEngine.Graphics.Metal;

public unsafe sealed partial class MetalGraphicsDriver : IGraphicsProfileSource, IGraphicsDeviceFeatureSource
{
    private readonly MTLCompileOptions compileOptions;
    private readonly MetalLibrary batchLibrary;
    private readonly MetalFeatures features;

    public uint ShaderApiVersion { get; }
    public bool UsesMetal4 => features.UseMetal4;
    GraphicsProfile IGraphicsProfileSource.Profile => new(FeatureSupport.Native, NoMsaa: !features.Msaa4x, ShaderPipeline: true);
    GraphicsDeviceCapabilities IGraphicsDeviceFeatureSource.DeviceCapabilities => features.Hardware;

    private static MetalLibrary CreateBatchLibrary(MetalDevice device, MTLCompileOptions options, out uint apiVersion)
    {
        // The SDK default is the runtime's upper bound. Never set an unrecognized enum on an old OS.
        uint standard = options.LanguageVersion;
        uint max = (standard >> 16) * 100 + (standard & 0xffff) * 10;
        var cap = Environment.GetEnvironmentVariable("WINDENGINE_METAL_MAX_MSL");
        if (!string.IsNullOrEmpty(cap))
        {
            if (!Version.TryParse(cap, out var version) || version.Major is < 1 or > 4 || version.Minor > 9)
                throw new ArgumentException("WINDENGINE_METAL_MAX_MSL requires a major.minor version.");
            max = Math.Min(max, (uint)(version.Major * 100 + version.Minor * 10));
        }
        uint min = device.IsMac ? 110u : 100u;
        NSError? error = null;
        ReadOnlySpan<uint> versions = [410, 400, 320, 310, 300, 240, 230, 220, 210, 200, 120, 110, 100];
        foreach (uint version in versions)
        {
            if (version > max || version < min) continue;
            options.LanguageVersion = (version / 100 << 16) + version % 100 / 10;
            var library = device.CreateLibrary(ShaderSource, options, out error);
            if (library == null) continue;
            apiVersion = version;
            return library;
        }
        throw new NotSupportedException($"No usable Metal language standard ({min}..{max}). {error?.LocalizedDescription}");
    }

    private MetalLibrary CompileShader(string source, string stage)
    {
        // Also accept previously packed WindFX assets and embedded Slang mesh sources.
        if (ShaderApiVersion < 230) source = MetalShaderSource.Legacy(source);
        return device.CreateLibrary(source, compileOptions, out var error)
            ?? throw new InvalidOperationException($"Metal {stage} shader compilation failed: {error?.LocalizedDescription}");
    }

    private readonly record struct MetalFeatures(int MaxTextureSize, int MaxColorTargets, bool Instancing, bool Msaa4x,
        bool Compute, bool UseMetal4, bool InlineBytes, GraphicsDeviceCapabilities Hardware, bool Packed, bool Pvrtc,
        bool Etc, bool Astc, bool AstcHdr, bool Bc)
    {
        internal static MetalFeatures Query(MetalDevice device, uint api)
        {
            bool Family(int id) => device.Supports("supportsFamily:", id);
            bool Legacy(int id) => device.Supports("supportsFeatureSet:", id);
            bool families = device.HasSelector("supportsFamily:");
            bool tv = device.Platform == MetalPlatform.TvOS;
            bool apple = families ? Family(1001) : !device.IsMac;
            bool apple2 = families ? Family(1002) : apple && (tv || Legacy(1));
            bool apple3 = families ? Family(1003) : apple && Legacy(tv ? 30003 : 4);
            bool mac2 = families ? Family(2002) : device.IsMac && Legacy(10005);
            bool modern = apple3 || mac2;
            bool hdr = families && Family(tv ? 1008 : 1006);
            bool bc = device.HasSelector("supportsBCTextureCompression") ? device.Flag("supportsBCTextureCompression") : device.IsMac;
            bool packed = apple && !device.IsSimulator;
            bool pvrtc = packed && device.Platform != MetalPlatform.VisionOS;
            bool msaa = modern && device.Supports("supportsTextureSampleCount:", IMultisampleRenderTargetDriver.SampleCount);
            bool metal4 = device.HasSelector("newMTL4CommandQueue") && Family(5002);
            bool use4 = Environment.GetEnvironmentVariable("WINDENGINE_METAL_COMMANDS") switch
            {
                "classic" => false,
                "4" when !metal4 => throw new NotSupportedException("Metal 4 command submission is unavailable on this device."),
                "4" => true,
                null or "" or "auto" => metal4 && api >= 400,
                _ => throw new ArgumentException("WINDENGINE_METAL_COMMANDS must be auto, classic or 4.")
            };
            GraphicsFeature hardware = GraphicsFeature.ComputeShader;
            if (device.Flag("supportsRaytracing")) hardware |= GraphicsFeature.RayTracing;
            if (families && Family(5001) && (mac2 || Family(1007))) hardware |= GraphicsFeature.MeshShader;
            if (apple3 || mac2 || device.IsMac && Legacy(10001)) hardware |= GraphicsFeature.Tessellation;
            var native = new GraphicsDeviceCapabilities(hardware, GraphicsFeature.GeometryShader | GraphicsFeature.ComputeShader |
                GraphicsFeature.Tessellation | GraphicsFeature.RayTracing | GraphicsFeature.MeshShader);
            bool full = api >= 200;
            return new(full && (modern || device.IsMac) ? 16384 : 8192, full ? 4 : 1,
                full && (modern || device.IsMac), full && msaa, full && device.HasSelector("maxThreadsPerThreadgroup"),
                use4, !use4 && full, native, packed, pvrtc, apple, apple2, hdr, bc);
        }

        // Metal validation can abort before allocation on an unsupported format.
        internal bool SupportsFormat(MTLPixelFormat format) => (int)format switch
        {
            0 => false,
            >= 40 and <= 43 => Packed,
            >= 130 and <= 153 => Bc,
            >= 160 and <= 167 => Pvrtc,
            >= 170 and <= 183 => Etc,
            >= 204 and <= 218 => Astc,
            >= 222 and <= 236 => AstcHdr,
            _ => true
        };
    }
}
