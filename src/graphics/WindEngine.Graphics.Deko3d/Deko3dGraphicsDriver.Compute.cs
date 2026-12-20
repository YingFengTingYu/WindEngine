using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Graphics.Deko3d;

public unsafe sealed partial class Deko3dGraphicsDriver
{
    private readonly DekoComputeDevice computeDevice;
    public ComputeDevice? ComputeDevice => disposed ? null : computeDevice;

    private sealed class DekoComputeDevice(Deko3dGraphicsDriver driver) : ComputeDevice(driver, "deko3d", "dksh", 1,
        new(new(1024, 1024, 64), 1024, new(int.MaxValue, 65535, 65535)))
    {
        protected internal override bool IsRenderThread => driver.host.IsRenderThread;
        protected internal override bool SupportsStorageImagesCore => true;

        protected internal override DeviceImage CreateStorageImageCore(int width, int height)
        {
            nint handle = Deko3dNative.CreateStorageImage(width, height);
            if (handle == 0) throw new InvalidOperationException("deko3d could not allocate a storage image.");
            var texture = new Deko3dTexture(driver, handle, width, height, false) { IsStorage = true };
            driver.textures.Add(texture);
            try { return new Deko3dDeviceImage(driver, texture); }
            catch { texture.Dispose(); throw; }
        }

        private Deko3dTexture GetStorageTexture(DeviceImage image)
        {
            if (image is not Deko3dDeviceImage { OwnsTexture: true, Texture: { IsStorage: true, IsDisposed: false } texture } ||
                !ReferenceEquals(texture.Owner, driver) || image.S != 0 || image.T != 0 ||
                image.Width != texture.Width || image.Height != texture.Height)
                throw new ArgumentException("Bind a complete storage image created by this compute device.", nameof(image));
            return texture;
        }

        protected internal override void ValidateStorageImage(DeviceImage image) => GetStorageTexture(image);

        protected internal override (object Native, Action Release) CreatePipelineCore(WindFxShader shader)
        {
            if (shader.CodeKind != WindFxShaderCodeKind.Binary)
                throw new ArgumentException("deko3d requires DKSH compute bytecode.", nameof(shader));
            var occupied = new HashSet<(uint, int)>();
            foreach (var parameter in shader.Parameters)
            {
                uint kind = BindingKind(parameter.Type);
                int slots = kind == 2 ? 8 : 16;
                if (parameter.Space != 0 || parameter.Binding < 0 || parameter.Binding >= slots || !occupied.Add((kind, parameter.Binding)))
                    throw new NotSupportedException($"Invalid deko3d compute slot for '{parameter.Name}'.");
            }

            fixed (byte* code = shader.Data.Span)
            {
                nint program = Deko3dNative.CreateComputeProgram(code, shader.Data.Length);
                if (program == 0) throw new InvalidOperationException("deko3d could not create the compute program.");
                return (program, () => Deko3dNative.DestroyComputeProgram(program));
            }
        }

        protected internal override (object Native, Action Release) CreateBufferCore(ComputeBufferKind kind, int sizeInBytes, int stride)
        {
            nint buffer = Deko3dNative.CreateComputeBuffer((uint)sizeInBytes, kind == ComputeBufferKind.Constant ? 1 : 0);
            if (buffer == 0) throw new InvalidOperationException("deko3d could not allocate a compute buffer.");
            return (buffer, () => Deko3dNative.DestroyComputeBuffer(buffer));
        }

        protected internal override (object Native, Action Release) CreateBindingsCore(ComputePipeline pipeline, ComputeBinding[] bindings)
        {
            var resources = new Deko3dNative.ComputeBinding[bindings.Length];
            for (int i = 0; i < bindings.Length; i++)
            {
                var slot = pipeline.Parameters[i];
                var binding = bindings[i];
                resources[i] = new()
                {
                    Kind = BindingKind(slot.Type),
                    Slot = (uint)slot.Binding,
                    Resource = binding.Image != null ? GetStorageTexture(binding.Image).TextureId : (nint)binding.Buffer.Native
                };
            }
            return (resources, null);
        }

        private static uint BindingKind(WindFxParameterType kind) => kind switch
        {
            WindFxParameterType.ConstantBuffer => 0,
            WindFxParameterType.StorageBuffer or WindFxParameterType.ReadWriteStorageBuffer => 1,
            WindFxParameterType.StorageImageRgba8 => 2,
            _ => throw new NotSupportedException($"Unsupported deko3d compute resource '{kind}'.")
        };

        protected internal override void WriteBufferCore(ComputeBuffer buffer, ReadOnlySpan<byte> data)
        {
            driver.SubmitPendingDraws();
            fixed (byte* source = data)
                if (Deko3dNative.TransferComputeBuffer((nint)buffer.Native, source, (uint)data.Length, 1) == 0)
                    throw new InvalidOperationException("deko3d compute buffer upload failed.");
        }

        protected internal override ValueTask ReadBufferCore(ComputeBuffer buffer, Memory<byte> destination)
        {
            driver.SubmitPendingDraws();
            fixed (byte* target = destination.Span)
                if (Deko3dNative.TransferComputeBuffer((nint)buffer.Native, target, (uint)destination.Length, 0) == 0)
                    throw new InvalidOperationException("deko3d compute buffer readback failed.");
            return ValueTask.CompletedTask;
        }

        protected internal override void DispatchCore(ComputeBindings bindings, uint x, uint y, uint z)
        {
            driver.SubmitPendingDraws();
            var resources = (Deko3dNative.ComputeBinding[])bindings.Native;
            fixed (Deko3dNative.ComputeBinding* entries = resources)
                if (Deko3dNative.DispatchCompute((nint)bindings.Pipeline.Native, entries, (uint)resources.Length, x, y, z) == 0)
                    throw new InvalidOperationException("deko3d compute dispatch failed.");
        }
    }
}
