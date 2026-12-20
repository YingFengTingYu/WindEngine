using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Graphics.WebGPU;

public enum WebGPUComputeLimit
{
    WorkgroupSizeX,
    WorkgroupSizeY,
    WorkgroupSizeZ,
    InvocationsPerWorkgroup,
    WorkgroupsPerDimension,
    BufferSize,
    UniformBufferBindingSize,
    StorageBufferBindingSize,
    StorageTexturesPerStage
}

/// <summary>Optional compute commands supplied by a WebGPU host. Resource tables are packed i32 values.</summary>
public interface IWebGPUComputeHost
{
    int GetComputeLimit(WebGPUComputeLimit limit);
    bool AllocateStorageTexture(int id, int width, int height);
    int CreateComputeBuffer(int byteLength, bool uniform);
    void WriteComputeBuffer(int id, nint pointer, int byteLength);
    Task<bool> ReadComputeBufferAsync(int id, nint pointer, int byteLength);
    /// <summary>Each parameter is group, slot, kind, and minimum size in bytes.</summary>
    int CreateComputePipeline(string source, string entryPoint, nint parameters, int count);
    /// <summary>Each resource is group, slot, resource ID, and a texture flag.</summary>
    int CreateComputeBindings(int pipeline, nint resources, int count);
    void DispatchCompute(int pipeline, int bindings, int x, int y, int z);
    void DeleteComputeObject(int kind, int id);
}

public sealed partial class WebGPUGraphicsDriver
{
    private readonly WebGPUComputeDevice? computeDevice;
    public ComputeDevice ComputeDevice => disposed ? null! : computeDevice!;

    private sealed class WebGPUComputeDevice(WebGPUGraphicsDriver driver, IWebGPUComputeHost host)
        : ComputeDevice(driver, "webgpu", "wgsl", 100, GetLimits(host))
    {
        private const int BufferObject = 0, PipelineObject = 1, BindingsObject = 2;
        private const int ParameterWords = 4;
        private readonly int renderThread = Environment.CurrentManagedThreadId;

        private static ComputeLimits GetLimits(IWebGPUComputeHost host)
        {
            uint groups = (uint)host.GetComputeLimit(WebGPUComputeLimit.WorkgroupsPerDimension);
            return new(new((uint)host.GetComputeLimit(WebGPUComputeLimit.WorkgroupSizeX), (uint)host.GetComputeLimit(WebGPUComputeLimit.WorkgroupSizeY),
                           (uint)host.GetComputeLimit(WebGPUComputeLimit.WorkgroupSizeZ)),
                (uint)host.GetComputeLimit(WebGPUComputeLimit.InvocationsPerWorkgroup), new(groups, groups, groups));
        }

        protected internal override bool IsRenderThread => Environment.CurrentManagedThreadId == renderThread;
        protected internal override bool SupportsStorageImagesCore => host.GetComputeLimit(WebGPUComputeLimit.StorageTexturesPerStage) > 0;

        protected internal override DeviceImage CreateStorageImageCore(int width, int height)
        {
            var image = new WebGPUDeviceImage(driver, width, height);
            var texture = driver.AssignTexture(image, false, allocate: false);
            try
            {
                driver.SubmitPendingDraws();
                if (!host.AllocateStorageTexture(texture.Id, width, height))
                    throw new InvalidOperationException("WebGPU could not allocate the storage texture.");
                texture.IsStorage = true;
                texture.AllocatedOnGpu = true;
                texture.AllocatedWidth = width;
                texture.AllocatedHeight = height;
                return image;
            }
            catch { image.Dispose(); throw; }
        }

        private WebGPUTexture GetStorageTexture(DeviceImage image)
        {
            if (image is not WebGPUDeviceImage { Texture: WebGPUTexture { IsStorage: true, IsDisposed: false } texture } ||
                image.S != 0 || image.T != 0 || image.Width != texture.Width || image.Height != texture.Height)
                throw new ArgumentException("Bind a complete storage image created by this compute device.", nameof(image));
            return texture;
        }

        protected internal override void ValidateStorageImage(DeviceImage image) => GetStorageTexture(image);

        protected internal override unsafe (object Native, Action Release) CreatePipelineCore(WindFxShader shader)
        {
            if (shader.CodeKind != WindFxShaderCodeKind.Source)
                throw new ArgumentException("WebGPU requires WGSL compute source.", nameof(shader));
            int[] metadata = new int[checked(shader.Parameters.Count * ParameterWords)];
            for (int i = 0; i < shader.Parameters.Count; i++)
            {
                var param = shader.Parameters[i];
                int kind = param.Type switch
                {
                    WindFxParameterType.ConstantBuffer => 0,
                    WindFxParameterType.StorageBuffer => 1,
                    WindFxParameterType.ReadWriteStorageBuffer => 2,
                    WindFxParameterType.StorageImageRgba8 when param.WriteOnly => 3,
                    WindFxParameterType.StorageImageRgba8 => 4,
                    _ => throw new NotSupportedException($"Unsupported WebGPU compute resource '{param.Name}'.")
                };
                metadata[i * ParameterWords] = param.Space;
                metadata[i * ParameterWords + 1] = param.Binding;
                metadata[i * ParameterWords + 2] = kind;
                metadata[i * ParameterWords + 3] = param.Size;
            }
            fixed (int* data = metadata)
            {
                int id = host.CreateComputePipeline(shader.GetSourceText(), shader.EntryPoint, (nint)data, shader.Parameters.Count);
                return TrackObject(PipelineObject, id);
            }
        }

        protected internal override (object Native, Action Release) CreateBufferCore(ComputeBufferKind kind, int sizeInBytes, int stride)
        {
            bool uniform = kind == ComputeBufferKind.Constant;
            var bindingLimit = uniform ? WebGPUComputeLimit.UniformBufferBindingSize : WebGPUComputeLimit.StorageBufferBindingSize;
            if (sizeInBytes > Math.Min(host.GetComputeLimit(WebGPUComputeLimit.BufferSize), host.GetComputeLimit(bindingLimit)))
                throw new ArgumentOutOfRangeException(nameof(sizeInBytes), "Buffer size exceeds the WebGPU binding limits.");
            return TrackObject(BufferObject, host.CreateComputeBuffer(sizeInBytes, uniform));
        }

        protected internal override unsafe (object Native, Action Release) CreateBindingsCore(ComputePipeline pipeline, ComputeBinding[] bindings)
        {
            int[] resources = new int[checked(bindings.Length * ParameterWords)];
            for (int i = 0; i < bindings.Length; i++)
            {
                var param = pipeline.Parameters[i];
                var resource = bindings[i];
                resources[i * ParameterWords] = param.Space;
                resources[i * ParameterWords + 1] = param.Binding;
                resources[i * ParameterWords + 2] = resource.Image == null ? (int)resource.Buffer!.Native : GetStorageTexture(resource.Image).Id;
                resources[i * ParameterWords + 3] = resource.Image != null ? 1 : 0;
            }
            fixed (int* data = resources)
                return TrackObject(BindingsObject, host.CreateComputeBindings((int)pipeline.Native, (nint)data, bindings.Length));
        }

        private (object, Action) TrackObject(int kind, int id)
        {
            if (id <= 0) throw new InvalidOperationException("WebGPU could not create a compute resource.");
            return (id, () => host.DeleteComputeObject(kind, id));
        }

        protected internal override unsafe void WriteBufferCore(ComputeBuffer buffer, ReadOnlySpan<byte> data)
        {
            driver.SubmitPendingDraws();
            fixed (byte* source = data)
                host.WriteComputeBuffer((int)buffer.Native, (nint)source, data.Length);
        }

        protected internal override async ValueTask ReadBufferCore(ComputeBuffer buffer, Memory<byte> destination)
        {
            driver.SubmitPendingDraws();
            using var pin = destination.Pin();
            nint pointer;
            unsafe { pointer = (nint)pin.Pointer; }
            if (!await host.ReadComputeBufferAsync((int)buffer.Native, pointer, destination.Length))
                throw new InvalidOperationException("WebGPU compute buffer readback failed.");
        }

        protected internal override void DispatchCore(ComputeBindings bindings, uint x, uint y, uint z)
        {
            driver.SubmitPendingDraws();
            host.DispatchCompute((int)bindings.Pipeline.Native, (int)bindings.Native, checked((int)x), checked((int)y), checked((int)z));
            foreach (var resource in bindings.Resources)
            {
                if (resource.Image is not { } image) continue;
                var texture = GetStorageTexture(image);
                texture.HasRenderTargetContent = true;
            }
        }
    }
}
