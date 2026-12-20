using WindEngine.Textures;
using WindEngine.Textures.Upload;
using WindEngine.Textures.Formats;
using WindEngine.Textures.Layout;

namespace WindEngine.Graphics.Rendering;

/// <summary>Features exposed by the active graphics API, even if WindEngine has no high-level API for them yet.</summary>
[Flags]
public enum GraphicsFeature
{
    None = 0,
    GeometryShader = 1,
    Tessellation = 2,
    ComputeShader = 4,
    RayTracing = 8,
    MeshShader = 16
}

/// <summary>Device capabilities for this context. An unreported feature is unknown, not a hardware limitation.</summary>
public readonly struct GraphicsDeviceCapabilities
{
    public GraphicsFeature Features { get; }
    public GraphicsFeature KnownFeatures { get; }

    public GraphicsDeviceCapabilities(GraphicsFeature features, GraphicsFeature known)
    {
        Features = features;
        KnownFeatures = known | features;
    }

    /// <summary>True if the driver reports all requested features.</summary>
    public bool Supports(GraphicsFeature features) => (Features & features) == features;
    public bool IsKnown(GraphicsFeature features) => (KnownFeatures & features) == features;

    internal const GraphicsFeature Direct3DQueries = GraphicsFeature.GeometryShader | GraphicsFeature.Tessellation |
        GraphicsFeature.ComputeShader | GraphicsFeature.RayTracing | GraphicsFeature.MeshShader;
}

public interface IGraphicsDeviceFeatureSource
{
    GraphicsDeviceCapabilities DeviceCapabilities { get; }
}

public enum FeatureSupport { Unsupported, Emulated, Limited, Native }
public enum TextureUsage { Sampled, RenderTarget }
public enum GeometrySubmission { DynamicBuffers, ClientArrays, UserPrimitives }

/// <summary>Physical allocation for a logical RGBA image. Padding never changes the public image region.</summary>
public readonly record struct TextureAllocation(FeatureSupport Support, int Width, int Height)
{
    public bool Available => Support != FeatureSupport.Unsupported;

    internal TextureAllocation Require(int width, int height)
    {
        if (!Available) throw new NotSupportedException($"No compatible texture allocation for {width}x{height}.");
        return this;
    }
}

public readonly record struct AssetTextureSupport(FeatureSupport Support, string Encoding, int Levels);
public readonly record struct TextureFormatSupport(string SourceEncoding, bool Compressed, AssetTextureSupport Upload);

public readonly record struct TextureCapabilities(int MaxWidth, int MaxHeight, FeatureSupport Npot,
    bool SquareOnly = false, bool PowerOfTwoTargets = false, int MaxAspectRatio = 0)
{
    /// <summary>Maximum physical asset width shared by the storage format and this device.</summary>
    public int MaxAssetWidth => Math.Min(MaxWidth, TextureLayout.MaxSide);
    public int MaxAssetHeight => Math.Min(MaxHeight, TextureLayout.MaxSide);
    public int MaxSize => Math.Min(MaxWidth, MaxHeight);

    /// <summary>Limited NPOT permits a clamped, single-level image. Emulated NPOT uses padded storage.</summary>
    public TextureAllocation Query(int width, int height, TextureUsage usage = TextureUsage.Sampled)
    {
        if (width <= 0 || height <= 0 || width > MaxWidth || height > MaxHeight) return default;
        int w = width, h = height;
        if (SquareOnly) w = h = Math.Max(w, h);
        if (MaxAspectRatio > 0)
        {
            w = Math.Max(w, (h - 1) / MaxAspectRatio + 1);
            h = Math.Max(h, (w - 1) / MaxAspectRatio + 1);
        }
        bool npot = !BclCompat.IsPow2(w) || !BclCompat.IsPow2(h);
        if (npot && Npot == FeatureSupport.Unsupported) return default;
        if (npot && (Npot == FeatureSupport.Emulated || usage == TextureUsage.RenderTarget && PowerOfTwoTargets))
        {
            if (w > 1 << 30 || h > 1 << 30) return default;
            w = (int)BclCompat.RoundUpToPowerOf2((uint)w);
            h = (int)BclCompat.RoundUpToPowerOf2((uint)h);
        }
        if (MaxAspectRatio > 0 && Npot == FeatureSupport.Emulated)
        {
            w = Math.Max(w, (int)BclCompat.RoundUpToPowerOf2((uint)((h - 1) / MaxAspectRatio + 1)));
            h = Math.Max(h, (int)BclCompat.RoundUpToPowerOf2((uint)((w - 1) / MaxAspectRatio + 1)));
        }
        if (w > MaxWidth || h > MaxHeight) return default;
        return new(w != width || h != height ? FeatureSupport.Emulated :
            npot ? Npot : FeatureSupport.Native, w, h);
    }
}

public readonly record struct PipelineCapabilities(bool FixedFunction, bool ProgrammableShaders, bool RenderEffects);
public readonly record struct TargetCapabilities(bool RenderToTexture, int MaxColorTargets, FeatureSupport Msaa4x);
public readonly record struct GeometryCapabilities(GeometrySubmission Submission, int MaxPrimitivesPerBatch,
    int MaxInstancesPerDraw)
{
    public FeatureSupport Instancing => MaxInstancesPerDraw > 1 ? FeatureSupport.Native :
        MaxInstancesPerDraw == 1 ? FeatureSupport.Emulated : FeatureSupport.Unsupported;
}

public readonly record struct MeshCapabilities(bool StaticMesh, bool DynamicMesh, int MaxSkinJoints)
{
    public FeatureSupport Skinning => MaxSkinJoints > 0 ? FeatureSupport.Native :
        DynamicMesh ? FeatureSupport.Emulated : FeatureSupport.Unsupported;
}

// Optional overrides for drivers whose interface implementation depends on the active context.
public interface IGraphicsProfileSource
{
    GraphicsProfile Profile { get; }
}

public readonly record struct GraphicsProfile(FeatureSupport Npot, bool FixedFunction = false,
    bool NoTargets = false, bool NoMeshes = false, bool NoMsaa = false, bool SquareOnly = false,
    bool PowerOfTwoTargets = false, GeometrySubmission Submission = GeometrySubmission.DynamicBuffers,
    int MaxPrimitivesPerBatch = 0, int MaxAspectRatio = 0, bool ShaderPipeline = false);

/// <summary>Capabilities of this context. Query again after a device reset or a driver fallback.
/// Texture dimensions are the driver limits for ordinary images. MSAA is verified per allocation.</summary>
public readonly struct GraphicsCapabilities
{
    private readonly IGraphicsDriver driver;
    /// <summary>Native capabilities, independent of which rendering paths are implemented.</summary>
    public GraphicsDeviceCapabilities Device { get; }
    public TextureCapabilities Textures { get; }
    public PipelineCapabilities Pipeline { get; }
    public TargetCapabilities Targets { get; }
    public GeometryCapabilities Geometry { get; }
    public MeshCapabilities Mesh { get; }
    public bool Compute => driver.ComputeDevice != null;

    internal GraphicsCapabilities(IGraphicsDriver driver)
    {
        this.driver = driver;
        Device = driver is IGraphicsDeviceFeatureSource sourceDevice ? sourceDevice.DeviceCapabilities :
            new(driver.ComputeDevice == null ? GraphicsFeature.None : GraphicsFeature.ComputeShader, GraphicsFeature.None);
        var profile = driver is IGraphicsProfileSource source ? source.Profile : new GraphicsProfile(FeatureSupport.Native);
        var textures = driver as IAssetTextureDriver;
        Textures = new(textures?.MaxAssetTextureWidth ?? TextureLayout.MaxSide, textures?.MaxAssetTextureHeight ?? TextureLayout.MaxSide,
            profile.Npot, profile.SquareOnly, profile.PowerOfTwoTargets, profile.MaxAspectRatio);
        bool effects = driver.SupportsRenderEffects;
        Pipeline = new(profile.FixedFunction, profile.ShaderPipeline || effects, effects);
        Targets = new(!profile.NoTargets, profile.NoTargets ? 0 : driver.MaxColorTargets,
            !profile.NoMsaa && !profile.NoTargets && driver is IMultisampleRenderTargetDriver
                ? FeatureSupport.Limited : FeatureSupport.Unsupported);
        var mesh = profile.NoMeshes ? null : driver as IStaticMeshDevice;
        Mesh = new(mesh != null, mesh is IDynamicMeshDevice, (mesh as ISkinnedMeshDevice)?.MaxSkinJoints ?? 0);
        Geometry = new(profile.Submission, profile.MaxPrimitivesPerBatch, mesh?.MaxInstancesPerDraw ?? 0);
    }

    public TextureAllocation QueryTexture(int width, int height, TextureUsage usage = TextureUsage.Sampled)
        => usage == TextureUsage.RenderTarget && !Targets.RenderToTexture ? default : Textures.Query(width, height, usage);

    /// <summary>List usable asset formats for this layout, including software conversions.
    /// Compressed describes the source. Upload.Encoding is the format sent to the driver.</summary>
    public IReadOnlyList<TextureFormatSupport> GetTextureFormats(int width, int height, int levels = 1)
    {
        var formats = new List<TextureFormatSupport>();
        foreach (string name in TextureFormatInfo.AssetEncodings())
        {
            var upload = QueryTextureFormat(name, width, height, levels);
            if (upload.Support != FeatureSupport.Unsupported)
                formats.Add(new(name, TextureFormatInfo.Get(name).Encoding != BlockEncoding.Pixels, upload));
        }
        return formats;
    }

    /// <summary>Query a tightly packed asset layout, e.g. rgba8888, rgb565, bc3, etc2-rgba or astc6x6.
    /// Use QueryAssetTexture for container formats with variable-size levels.</summary>
    public AssetTextureSupport QueryTextureFormat(string encoding, int width, int height, int levels = 1)
    {
        if (string.IsNullOrEmpty(encoding) || width < 1 || height < 1 ||
            width > Textures.MaxAssetWidth || height > Textures.MaxAssetHeight || levels is < 1 or > TextureLayout.MaxLevels)
            return default;
        encoding = TextureFormatInfo.CanonicalName(encoding.ToLowerInvariant());
        if (encoding is "etc1s" or "uastc") return default;
        TextureFormatInfo format;
        try { format = TextureFormatInfo.Get(encoding); }
        catch (NotSupportedException) { return default; }
        var mips = new AssetMip[levels];
        int offset = 0;
        for (int i = 0; i < levels; i++)
        {
            if (format.Twiddled && (!BclCompat.IsPow2(width) || !BclCompat.IsPow2(height))) return default;
            var (pitch, length) = format.Measure(width, height);
            mips[i] = new(width, height, offset, length, pitch);
            offset += length;
            if (width == 1 && height == 1 && i + 1 < levels) return default;
            width = Math.Max(width / 2, 1);
            height = Math.Max(height / 2, 1);
        }
        return QueryAssetTexture(new(encoding, "premultiplied", "srgb", mips), offset);
    }

    /// <summary>Use the real upload planner, including format conversion and dropping unavailable mip levels.
    /// Invalid asset metadata still throws. Call on the graphics thread.</summary>
    public AssetTextureSupport QueryAssetTexture(AssetTextureInfo texture, int byteLength)
    {
        try
        {
            var plan = TextureUploadPlanner.PlanForDevice(driver as IAssetTextureDriver, texture, byteLength);
            var first = plan.UploadLevels[0];
            if (!QueryTexture(first.Width, first.Height).Available) return default;
            var support = plan.UploadLevels.Length < texture.Mips.Count ? FeatureSupport.Limited :
                plan.Native && plan.UploadEncoding == texture.Encoding ? FeatureSupport.Native : FeatureSupport.Emulated;
            return new(support, plan.UploadEncoding, plan.UploadLevels.Length);
        }
        catch (NotSupportedException) { return default; }
    }
}

public static class GraphicsCapabilityExtensions
{
    public static GraphicsCapabilities GetCapabilities(this IGraphicsDriver driver)
        => new(driver ?? throw new ArgumentNullException(nameof(driver)));
}
