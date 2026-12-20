using System;
using System.Threading.Tasks;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Input;
using WindEngine.Text.Unicode;
using WindEngine.Resources;
using WindEngine.Resources.Loading;

public static class Portable
{
    public static void Check()
    {
        var pad = new InputGamePadFrame();
        pad[1] = new InputGamePadState(42, default, default);
        var triangle = new TriangleVertices();
        triangle[1] = new TriVertex(42, 0);
        RenderEffectParameterSnapshot snapshot = default;
        snapshot[0] = 42;
        var rune = UnicodeScalar.DecodeRune("😀".AsSpan(), out int length);
        if (pad[1].DeviceId != 42 || triangle[1].X != 42 || triangle[1..2][0].X != 42 ||
            snapshot.AsReadOnlySpan()[0] != 42 || rune.Value != 0x1f600 || length != 2)
            throw new Exception("Incorrect portable API result.");
        Console.WriteLine("PASS portable caller on " + Environment.Version);
    }
}

// This project has no InternalsVisibleTo grants. Every backend entry point must be overridable.
internal sealed class ExternalDevice : ComputeDevice
{
    public ExternalDevice(IGraphicsDriver driver) : base(driver, "test", "test", 1, default) { }
    protected override bool IsRenderThread => true;
    protected override bool SupportsStorageImagesCore => false;
    protected override DeviceImage CreateStorageImageCore(int width, int height) => throw new NotSupportedException();
    protected override void ValidateStorageImage(DeviceImage image) => throw new NotSupportedException();
    protected override (object Native, Action Release) CreatePipelineCore(WindFxShader shader) => throw new NotSupportedException();
    protected override (object Native, Action Release) CreateBufferCore(ComputeBufferKind kind, int sizeInBytes, int stride)
        => (new byte[sizeInBytes], () => { });
    protected override (object Native, Action Release) CreateBindingsCore(ComputePipeline pipeline, ComputeBinding[] bindings)
        => throw new NotSupportedException();
    protected override void WriteBufferCore(ComputeBuffer buffer, ReadOnlySpan<byte> data)
        => data.CopyTo((byte[])GetNativeResource(buffer));
    protected override ValueTask ReadBufferCore(ComputeBuffer buffer, Memory<byte> destination)
    {
        ((byte[])GetNativeResource(buffer)).AsSpan().CopyTo(destination.Span);
        return default;
    }
    protected override void DispatchCore(ComputeBindings bindings, uint x, uint y, uint z) => throw new NotSupportedException();
}

internal sealed class ExternalLoader : IResourceLoader<BinaryResource>, IResourcePreparer
{
    public int FormatVersion => 1;
    public string Type => "example.bytes";
    public BinaryResource Load(ResourceLoadContext context, ResourcePayload payload) => new BinaryResource(payload.Bytes);
    public ResourcePreparation Plan(IResourcePackage package, ResourceDescriptor descriptor)
        => new ResourcePreparation(0, () => package.Acquire(descriptor), (context, payload) => Load(context, payload));
}
