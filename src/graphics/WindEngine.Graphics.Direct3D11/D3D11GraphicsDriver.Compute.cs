using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Direct3D11.Interop;
using WindEngine.Graphics.Direct3D11.Bindings;
using DxgiFormat = WindEngine.Graphics.Direct3D11.Bindings.Format;
using D3D11Map = WindEngine.Graphics.Direct3D11.Bindings.Map;

namespace WindEngine.Graphics.Direct3D11;

public unsafe sealed partial class D3D11GraphicsDriver
{
    private readonly D3D11ComputeDevice computeDevice;

    public ComputeDevice? ComputeDevice => disposed ? null : computeDevice;

    private sealed class D3D11ComputeDevice(D3D11GraphicsDriver driver) : ComputeDevice(driver, "d3d11", "dxbc", driver.EffectFeatureVersion,
        new(new(1024, 1024, 64), 1024, new(65535, 65535, 65535)))
    {
        private const uint TypedUnorderedAccessView = 0x02000000;
        private const uint StructuredBufferMiscFlag = 0x40;
        private const uint BufferViewDimension = 1;
        protected internal override int ScoreShader(WindFxShader shader)
            => base.ScoreShader(shader) >= 0 && Direct3DShaders.IsCompute(shader, 0x50) ? 0 : -1;
        protected internal override bool IsRenderThread => driver.host.IsRenderThread;

        protected internal override bool SupportsStorageImagesCore
        {
            get
            {
                uint support = 0;
                return driver.device.CheckFormatSupport(DxgiFormat.FormatR8G8B8A8Unorm, ref support) >= 0 &&
                    (support & TypedUnorderedAccessView) != 0;
            }
        }

        protected internal override DeviceImage CreateStorageImageCore(int width, int height)
        {
            var texture = driver.CreateTextureResource(width, height, DxgiFormat.FormatR8G8B8A8Unorm, false, false, storage: true);
            driver.ownedTextures.Add(texture);
            try
            {
                return new D3D11DeviceImage(driver, texture);
            }
            catch
            {
                texture.Dispose();
                throw;
            }
        }

        private D3D11Texture GetStorageTexture(DeviceImage image)
        {
            if (image is not D3D11DeviceImage { OwnsTexture: true, Texture: { } texture } ||
                !ReferenceEquals(texture.Owner, driver) || texture.IsDisposed || !HasHandle(texture.StorageView) ||
                image.S != 0 || image.T != 0 || image.Width != texture.Width || image.Height != texture.Height)
                throw new ArgumentException("Bind a complete storage image created by this compute device.", nameof(image));
            return texture;
        }

        protected internal override void ValidateStorageImage(DeviceImage image) => GetStorageTexture(image);

        protected internal override (object, Action) CreatePipelineCore(WindFxShader shader)
        {
            if (shader.CodeKind != WindFxShaderCodeKind.Binary)
                throw new ArgumentException("D3D11 requires DXBC compute bytecode.", nameof(shader));

            var occupied = new HashSet<(WindFxParameterType Type, int Slot)>();
            foreach (var parameter in shader.Parameters)
            {
                var type = parameter.Type == WindFxParameterType.StorageImageRgba8 ? WindFxParameterType.ReadWriteStorageBuffer : parameter.Type;
                int slots = type switch
                {
                    WindFxParameterType.ConstantBuffer => 14,
                    WindFxParameterType.StorageBuffer => 128,
                    WindFxParameterType.ReadWriteStorageBuffer => 8,
                    _ => 0
                };
                if (parameter.Space != 0 || (uint)parameter.Binding >= slots || !occupied.Add((type, parameter.Binding)))
                    throw new NotSupportedException($"Invalid D3D11 compute register for '{parameter.Name}'.");
            }

            ComPtr<ID3D11ComputeShader> native = default;
            fixed (byte* bytecode = shader.Data.Span)
            {
                int result = driver.device.CreateComputeShader(bytecode, (nuint)shader.Data.Length, ref native);
                if (result < 0)
                {
                    DisposeIfSet(native);
                    Check(result);
                }
            }

            return (native, () => DisposeIfSet(native));
        }

        protected internal override (object, Action) CreateBufferCore(ComputeBufferKind kind, int sizeInBytes, int stride)
        {
            bool constant = kind == ComputeBufferKind.Constant;
            if ((constant && sizeInBytes > 65536) || (!constant && stride > 2048))
                throw new ArgumentOutOfRangeException(nameof(sizeInBytes), "The buffer layout exceeds D3D11 limits.");

            BufferDesc description = new()
            {
                ByteWidth = (uint)sizeInBytes,
                Usage = Usage.Default,
                BindFlags = (uint)(constant ? BindFlag.ConstantBuffer : BindFlag.ShaderResource | BindFlag.UnorderedAccess),
                MiscFlags = constant ? 0 : StructuredBufferMiscFlag,
                StructureByteStride = (uint)stride
            };
            var resource = new BufferResource();
            try
            {
                Check(driver.device.CreateBuffer(ref description, null, ref resource.Buffer));
                if (!constant)
                {
                    uint elements = (uint)(sizeInBytes / stride);
                    ShaderResourceViewDesc srv = new() { ViewDimension = BufferViewDimension, NumElements = elements };
                    UnorderedAccessViewDesc uav = new() { ViewDimension = BufferViewDimension, NumElements = elements };
                    Check(driver.device.CreateShaderResourceView(resource.Buffer, &srv, ref resource.ReadView));
                    Check(driver.device.CreateUnorderedAccessView(resource.Buffer, &uav, ref resource.WriteView));
                }
                return (resource, resource.Release);
            }
            catch
            {
                resource.Release();
                throw;
            }
        }

        protected internal override (object, Action) CreateBindingsCore(ComputePipeline pipeline, ComputeBinding[] bindings) => (null, null);

        protected internal override void WriteBufferCore(ComputeBuffer buffer, ReadOnlySpan<byte> data)
        {
            var resource = (BufferResource)buffer.Native;
            driver.Flush();
            fixed (byte* bytes = data)
                driver.deviceContext.UpdateSubresource(resource.Buffer, 0, null, bytes, 0, 0);
        }

        protected internal override ValueTask ReadBufferCore(ComputeBuffer buffer, Memory<byte> destination)
        {
            var resource = (BufferResource)buffer.Native;
            driver.Flush();
            BufferDesc description = new() { ByteWidth = (uint)buffer.SizeInBytes, Usage = Usage.Staging, CPUAccessFlags = (uint)CpuAccessFlag.Read };
            ComPtr<ID3D11Buffer> staging = default;
            try
            {
                Check(driver.device.CreateBuffer(ref description, null, ref staging));
                driver.deviceContext.CopyResource(staging, resource.Buffer);
                MappedSubresource mapped = default;
                Check(driver.deviceContext.Map(staging, 0, D3D11Map.Read, 0, ref mapped));
                try { new ReadOnlySpan<byte>(mapped.PData, buffer.SizeInBytes).CopyTo(destination.Span); }
                finally { driver.deviceContext.Unmap(staging, 0); }
                return ValueTask.CompletedTask;
            }
            finally
            {
                DisposeIfSet(staging);
            }
        }

        protected internal override void DispatchCore(ComputeBindings bindings, uint x, uint y, uint z)
        {
            driver.Flush();
            var context = driver.deviceContext;
            var shader = (ComPtr<ID3D11ComputeShader>)bindings.Pipeline.Native;
            var parameters = bindings.Pipeline.Parameters;
            // Batch drawing leaves its first sampled texture bound. Unbind it before any UAV binding.
            driver.UnbindShaderResource();
            context.CSSetShader(shader.Handle);
            try
            {
                for (int i = 0; i < parameters.Length; i++)
                    Bind(context, parameters[i], bindings.Resources[i], clear: false);
                context.Dispatch(x, y, z);
            }
            finally
            {
                for (int i = 0; i < parameters.Length; i++)
                    Bind(context, parameters[i], default, clear: true);
                context.CSSetShader(null);
            }
        }

        private void Bind(ComPtr<ID3D11DeviceContext> context, WindFxShaderParameter parameter, ComputeBinding binding, bool clear)
        {
            uint slot = (uint)parameter.Binding;
            var buffer = binding.Buffer?.Native as BufferResource;
            switch (parameter.Type)
            {
                case WindFxParameterType.ConstantBuffer:
                    context.CSSetConstantBuffer(slot, clear ? null : buffer.Buffer.Handle);
                    break;
                case WindFxParameterType.StorageBuffer:
                    context.CSSetShaderResource(slot, clear ? null : buffer.ReadView.Handle);
                    break;
                case WindFxParameterType.ReadWriteStorageBuffer:
                    context.CSSetUnorderedAccessView(slot, clear ? null : buffer.WriteView.Handle);
                    break;
                case WindFxParameterType.StorageImageRgba8:
                    context.CSSetUnorderedAccessView(slot, clear ? null : GetStorageTexture(binding.Image).StorageView.Handle);
                    break;
            }
        }

        private sealed class BufferResource
        {
            public ComPtr<ID3D11Buffer> Buffer;
            public ComPtr<ID3D11ShaderResourceView> ReadView;
            public ComPtr<ID3D11UnorderedAccessView> WriteView;

            public void Release()
            {
                DisposeIfSet(WriteView);
                DisposeIfSet(ReadView);
                DisposeIfSet(Buffer);
            }
        }
    }
}
