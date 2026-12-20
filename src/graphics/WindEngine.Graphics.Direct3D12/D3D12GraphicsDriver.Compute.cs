using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Direct3D12.Interop;
using WindEngine.Graphics.Direct3D12.Bindings;
using DxgiFormat = WindEngine.Graphics.Direct3D12.Bindings.Format;

namespace WindEngine.Graphics.Direct3D12;

public unsafe sealed partial class D3D12GraphicsDriver
{
    private readonly D3D12ComputeDevice computeDevice;
    public ComputeDevice? ComputeDevice => disposed ? null : computeDevice;

    private bool SupportsComputeStorageImages()
    {
        const uint formatSupportFeature = 3, typedStore = 0x80;
        uint* support = stackalloc uint[3] { (uint)DxgiFormat.FormatR8G8B8A8Unorm, 0, 0 };
        return device.CheckDeviceFeature(formatSupportFeature, support, 3 * sizeof(uint)) >= 0 && (support[2] & typedStore) != 0;
    }

    private void DeferGpuRelease(Action action)
    {
        if (disposed) { action(); return; }
        var release = new DeferredResourceRelease(default, fenceValue, -1, -1, Release: action);
        if (commandListOpen) pendingResourceReleases.Add(release);
        else QueueDeferredResourceRelease(release);
    }

    private sealed class D3D12ComputeDevice(D3D12GraphicsDriver driver, bool storageImages) : ComputeDevice(driver, "d3d12", "dxil", 1200,
        new(new(1024, 1024, 64), 1024, new(65535, 65535, 65535)))
    {
        protected internal override int ScoreShader(WindFxShader shader)
            => base.ScoreShader(shader) >= 0 ? Direct3DShaders.ScoreD3D12(shader, driver.ShaderModel) : -1;
        protected internal override bool IsRenderThread => driver.host.IsRenderThread;
        protected internal override bool SupportsStorageImagesCore => storageImages;

        protected internal override DeviceImage CreateStorageImageCore(int width, int height)
        {
            if (width > 16384 || height > 16384)
                throw new ArgumentOutOfRangeException(nameof(width), "Storage image exceeds the D3D12 texture dimensions.");
            var texture = driver.CreateTextureResource(width, height, DxgiFormat.FormatR8G8B8A8Unorm,
                false, false, ResourceStates.PixelShaderResource, storage: true);
            driver.ownedTextures.Add(texture);
            try { return new D3D12DeviceImage(driver, texture); }
            catch { texture.Dispose(); throw; }
        }

        private D3D12Texture GetStorageTexture(DeviceImage image)
        {
            if (image is not D3D12DeviceImage { OwnsTexture: true, Texture: { UavIndex: >= 0, IsDisposed: false } texture } ||
                !ReferenceEquals(texture.Owner, driver) || image.S != 0 || image.T != 0 ||
                image.Width != texture.Width || image.Height != texture.Height)
                throw new ArgumentException("Bind a complete storage image created by this compute device.", nameof(image));
            return texture;
        }

        protected internal override void ValidateStorageImage(DeviceImage image) => GetStorageTexture(image);

        protected internal override (object, Action) CreatePipelineCore(WindFxShader shader)
        {
            if (shader.CodeKind != WindFxShaderCodeKind.Binary)
                throw new ArgumentException("D3D12 requires DXIL compute bytecode.", nameof(shader));

            int count = shader.Parameters.Count;
            int imageCount = shader.Parameters.Count(parameter => parameter.Type == WindFxParameterType.StorageImageRgba8);
            if (count * 2L - imageCount > 64 || (imageCount != 0 && !storageImages))
                throw new NotSupportedException("The compute shader resource layout exceeds the D3D12 limits.");

            var occupied = new HashSet<(RootParameterType Type, int Space, int Slot)>();
            var rootParameters = stackalloc RootParameter[count];
            var ranges = stackalloc DescriptorRange[imageCount];
            int imageIndex = 0;
            for (int i = 0; i < count; i++)
            {
                var parameter = shader.Parameters[i];
                RootParameterType type = BufferBinding(parameter.Type);
                if (parameter.Space < 0 || parameter.Binding < 0 || !occupied.Add((type, parameter.Space, parameter.Binding)))
                    throw new NotSupportedException($"Invalid D3D12 compute register for '{parameter.Name}'.");
                rootParameters[i] = new()
                {
                    ParameterType = parameter.Type == WindFxParameterType.StorageImageRgba8 ? RootParameterType.TypeDescriptorTable : type,
                    ShaderVisibility = ShaderVisibility.All
                };
                uint slot = (uint)parameter.Binding, space = (uint)parameter.Space;
                if (parameter.Type == WindFxParameterType.StorageImageRgba8)
                {
                    ranges[imageIndex] = new(DescriptorRangeType.Uav, 1, slot, space, DescriptorRangeOffsetAppend);
                    rootParameters[i].DescriptorTable = new RootDescriptorTable(1, ranges + imageIndex++);
                }
                else
                    rootParameters[i].Descriptor = new RootDescriptor { ShaderRegister = slot, RegisterSpace = space };
            }

            var pipeline = new PipelineResource();
            ComPtr<ID3D10Blob> blob = default, error = default;
            try
            {
                RootSignatureDesc rootDesc = new((uint)count, rootParameters, 0, null, 0);
                Check(driver.d3d12.SerializeRootSignature(&rootDesc, D3DRootSignatureVersion.Version1, ref blob, ref error));
                Check(driver.device.CreateRootSignature(0, D3D12Compat.GetBufferPointer(blob), D3D12Compat.GetBufferSize(blob), out pipeline.Root));
                fixed (byte* code = shader.Data.Span)
                {
                    ComputePipelineStateDesc desc = new() { RootSignature = pipeline.Root.Handle, Shader = new(code, (nuint)shader.Data.Length) };
                    Check(driver.device.CreateComputePipelineState(ref desc, out pipeline.State));
                }
                return (pipeline, () => driver.DeferGpuRelease(pipeline.Release));
            }
            catch { pipeline.Release(); throw; }
            finally { DisposeIfSet(blob); DisposeIfSet(error); }
        }

        private static RootParameterType BufferBinding(WindFxParameterType type) => type switch
        {
            WindFxParameterType.ConstantBuffer => RootParameterType.TypeCbv,
            WindFxParameterType.StorageBuffer => RootParameterType.TypeSrv,
            WindFxParameterType.ReadWriteStorageBuffer or WindFxParameterType.StorageImageRgba8 => RootParameterType.TypeUav,
            _ => throw new NotSupportedException($"Unsupported D3D12 compute binding '{type}'.")
        };

        protected internal override (object, Action) CreateBufferCore(ComputeBufferKind kind, int sizeInBytes, int stride)
        {
            if ((kind == ComputeBufferKind.Constant && sizeInBytes > 65536) || stride > 2048)
                throw new ArgumentOutOfRangeException(nameof(sizeInBytes), "The buffer layout exceeds D3D12 limits.");
            var description = CreateBufferDescription((ulong)(kind == ComputeBufferKind.Constant ? Align(sizeInBytes, 256) : sizeInBytes));
            if (kind == ComputeBufferKind.Storage) description.Flags = ResourceFlags.AllowUnorderedAccess;
            var resource = driver.CreateCommittedResource(HeapType.Default, description, ResourceStates.Common, null);
            return (new BufferResource(resource), () => driver.DeferResourceRelease(resource));
        }

        protected internal override (object, Action) CreateBindingsCore(ComputePipeline pipeline, ComputeBinding[] bindings) => (null, null);

        private void BeginCommands()
        {
            driver.Flush();
            driver.EnsureCommandList();
        }

        private void TransitionBuffer(BufferResource buffer, ResourceStates state)
        {
            if (buffer.Generation != driver.commandListGeneration)
            {
                // Buffer resources decay to COMMON between ExecuteCommandLists calls.
                buffer.Generation = driver.commandListGeneration;
                buffer.State = ResourceStates.Common;
            }
            if (buffer.State == state)
            {
                if (state == ResourceStates.UnorderedAccess)
                {
                    ResourceBarrier barrier = new() { Type = ResourceBarrierType.UnorderedAccess };
                    barrier.Anonymous.UnorderedAccessResource = buffer.Resource.Handle;
                    driver.commandList.ResourceBarrier(1, ref barrier);
                }
                return;
            }
            driver.TransitionResource(buffer.Resource, buffer.State, state);
            buffer.State = state;
        }

        protected internal override void WriteBufferCore(ComputeBuffer buffer, ReadOnlySpan<byte> data)
        {
            var native = (BufferResource)buffer.Native;
            BeginCommands();
            var upload = driver.CreateCommittedResource(HeapType.Upload, CreateBufferDescription((ulong)data.Length), ResourceStates.GenericRead, null);
            try
            {
                void* mapped;
                Check(upload.Map(0, null, &mapped));
                try { data.CopyTo(new Span<byte>(mapped, data.Length)); }
                finally { upload.Unmap(0, null); }
                TransitionBuffer(native, ResourceStates.CopyDest);
                driver.commandList.CopyBuffer(native.Resource, upload, (ulong)data.Length);
            }
            finally { driver.DeferResourceRelease(upload); }
        }

        protected internal override ValueTask ReadBufferCore(ComputeBuffer buffer, Memory<byte> destination)
        {
            var native = (BufferResource)buffer.Native;
            BeginCommands();
            var readback = driver.CreateCommittedResource(HeapType.Readback, CreateBufferDescription((ulong)destination.Length), ResourceStates.CopyDest, null);
            try
            {
                TransitionBuffer(native, ResourceStates.CopySource);
                driver.commandList.CopyBuffer(readback, native.Resource, (ulong)destination.Length);
                driver.ExecuteAndWait();
                void* mapped;
                Check(readback.Map(0, null, &mapped));
                try { new ReadOnlySpan<byte>(mapped, destination.Length).CopyTo(destination.Span); }
                finally { readback.Unmap(0, null); }
                return ValueTask.CompletedTask;
            }
            finally { driver.DeferResourceRelease(readback); }
        }

        protected internal override void DispatchCore(ComputeBindings bindings, uint x, uint y, uint z)
        {
            BeginCommands();
            var pipeline = (PipelineResource)bindings.Pipeline.Native;
            var list = driver.commandList;
            list.SetPipelineState(pipeline.State);
            list.SetComputeRootSignature(pipeline.Root);
            list.SetDescriptorHeaps(1, ref driver.srvHeap);

            for (int i = 0; i < bindings.Resources.Length; i++)
            {
                var resource = bindings.Resources[i];
                if (resource.Image != null)
                {
                    var texture = GetStorageTexture(resource.Image);
                    driver.Transition(texture, ResourceStates.UnorderedAccess);
                    list.SetComputeRootDescriptorTable((uint)i, texture.Uav);
                    continue;
                }
                var buffer = (BufferResource)resource.Buffer.Native;
                var type = BufferBinding(bindings.Pipeline.Parameters[i].Type);
                TransitionBuffer(buffer, type switch
                {
                    RootParameterType.TypeCbv => ResourceStates.VertexAndConstantBuffer,
                    RootParameterType.TypeSrv => ResourceStates.NonPixelShaderResource,
                    _ => ResourceStates.UnorderedAccess
                });
                list.SetComputeRootBuffer(type, (uint)i, buffer.Resource.GetGPUVirtualAddress());
            }

            list.Dispatch(x, y, z);
            foreach (var resource in bindings.Resources)
                if (resource.Image != null)
                    driver.Transition(GetStorageTexture(resource.Image), ResourceStates.PixelShaderResource);

            driver.appliedPipelineState = 0;
            driver.appliedSrvValid = false;
            driver.renderTargetBound = false;
        }

        private sealed class BufferResource(ComPtr<ID3D12Resource> resource)
        {
            public readonly ComPtr<ID3D12Resource> Resource = resource;
            public ResourceStates State;
            public ulong Generation;
        }

        private sealed class PipelineResource
        {
            public ComPtr<ID3D12RootSignature> Root;
            public ComPtr<ID3D12PipelineState> State;
            public void Release() { DisposeIfSet(State); DisposeIfSet(Root); }
        }
    }
}
