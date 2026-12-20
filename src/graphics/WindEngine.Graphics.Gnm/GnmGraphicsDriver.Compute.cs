using System.Buffers.Binary;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using static WindEngine.Graphics.Gnm.GnmNative;

namespace WindEngine.Graphics.Gnm;

public sealed unsafe partial class GnmGraphicsDriver
{
    private readonly Compute compute;
    public ComputeDevice? ComputeDevice => disposed ? null : compute;

    private sealed class Compute(GnmGraphicsDriver owner) : ComputeDevice(owner, "gnm", "gfx700-compute", 1,
        new(new(1024, 1024, 64), 1024, new(65535, 65535, 65535)))
    {
        protected internal override bool IsRenderThread => Environment.CurrentManagedThreadId == owner.renderThread;
        protected internal override bool SupportsStorageImagesCore => true;

        protected internal override DeviceImage CreateStorageImageCore(int width, int height)
        {
            owner.ValidateSize(width, height);
            return new Surface(owner, width, height, false) { StorageImage = true };
        }

        protected internal override void ValidateStorageImage(DeviceImage image)
        {
            if (image is not Surface { StorageImage: true, IsDisposed: false } || image.GraphicsDriver != owner)
                throw new ArgumentException("Expected a storage image created by this GNM device.", nameof(image));
        }

        private static uint Kind(WindFxParameterType type) => type switch
        {
            WindFxParameterType.ConstantBuffer => 1,
            WindFxParameterType.StorageBuffer => 2,
            WindFxParameterType.ReadWriteStorageBuffer => 3,
            WindFxParameterType.StorageImageRgba8 => 4,
            _ => throw new NotSupportedException($"Unsupported GNM compute resource {type}.")
        };

        private void ReleaseBuffer(nint buffer)
        {
            if (!owner.disposed) Check(FreeBuffer(owner.device, buffer), "free compute resource");
        }

        protected internal override (object Native, Action Release) CreatePipelineCore(WindFxShader shader)
        {
            var code = shader.Data.Span;
            if (shader.CodeKind != WindFxShaderCodeKind.Binary || code.Length < 32 || !code[..4].SequenceEqual("GCS1"u8))
                throw new InvalidDataException("Expected a GFX7 compute binary.");
            uint layout = 0;
            foreach (var parameter in shader.Parameters)
            {
                int shift = parameter.Binding * 4;
                if (parameter.Space != 0 || parameter.Binding is < 0 or >= 8 || (layout & (15u << shift)) != 0)
                    throw new NotSupportedException($"Invalid GNM compute slot for {parameter.Name}.");
                layout |= Kind(parameter.Type) << shift;
            }
            if (layout != BinaryPrimitives.ReadUInt32LittleEndian(code[12..]))
                throw new InvalidDataException("GNM shader bindings differ from WindFX reflection.");
            for (int i = 0; i < 3; ++i)
                if (shader.ThreadGroupSize[i] != BinaryPrimitives.ReadUInt32LittleEndian(code[(16 + i * 4)..]))
                    throw new InvalidDataException("GNM workgroup dimensions differ from WindFX reflection.");
            nint program;
            fixed (byte* bytes = code)
                Check(CreateCompute(owner.device, bytes, code.Length, out program), "create compute program");
            return (program, () => ReleaseBuffer(program));
        }

        protected internal override (object Native, Action Release) CreateBufferCore(ComputeBufferKind kind, int sizeInBytes, int stride)
        {
            Check(GnmNative.CreateBuffer(owner.device, sizeInBytes, out nint buffer), "create compute buffer");
            return (buffer, () => ReleaseBuffer(buffer));
        }

        protected internal override (object Native, Action Release) CreateBindingsCore(ComputePipeline pipeline, ComputeBinding[] bindings)
        {
            var descriptors = new GnmBinding[bindings.Length];
            for (int i = 0; i < descriptors.Length; ++i)
            {
                var slot = pipeline.Parameters[i];
                var resource = bindings[i];
                nint handle = resource.Image is Surface image ? image.Handle : (nint)resource.Buffer.Native;
                descriptors[i] = new(Kind(slot.Type), (uint)slot.Binding, handle);
            }
            return (descriptors, null);
        }

        protected internal override void WriteBufferCore(ComputeBuffer buffer, ReadOnlySpan<byte> data)
        {
            fixed (byte* bytes = data)
                Check(TransferBuffer(owner.device, (nint)buffer.Native, bytes, data.Length, 1), "write compute buffer");
        }

        protected internal override ValueTask ReadBufferCore(ComputeBuffer buffer, Memory<byte> destination)
        {
            fixed (byte* bytes = destination.Span)
                Check(TransferBuffer(owner.device, (nint)buffer.Native, bytes, destination.Length, 0), "read compute buffer");
            return ValueTask.CompletedTask;
        }

        protected internal override void DispatchCore(ComputeBindings bindings, uint x, uint y, uint z)
        {
            owner.FlushDraws();
            var descriptors = (GnmBinding[])bindings.Native;
            fixed (GnmBinding* entries = descriptors)
                Check(GnmNative.Dispatch(owner.device, (nint)bindings.Pipeline.Native, entries, descriptors.Length, x, y, z),
                    "dispatch compute");
        }
    }
}
