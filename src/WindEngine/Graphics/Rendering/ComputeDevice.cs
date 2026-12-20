using WindEngine.Graphics.Imaging;
namespace WindEngine.Graphics.Rendering;

public readonly record struct ComputeGroupSize(uint X, uint Y, uint Z);

/// <summary>Limits enforced by the compute device for workgroup sizes and dispatch counts.</summary>
public readonly record struct ComputeLimits(ComputeGroupSize MaxWorkgroupSize, uint MaxThreadsPerWorkgroup, ComputeGroupSize MaxDispatchGroups);

public enum ComputeBufferKind
{
    Constant,
    Storage
}

public readonly struct ComputeBinding
{
    public ComputeBinding(string name, ComputeBuffer buffer)
    {
        Name = name;
        Buffer = buffer ?? throw new ArgumentNullException(nameof(buffer));
    }

    public ComputeBinding(string name, DeviceImage image)
    {
        Name = name;
        Image = image ?? throw new ArgumentNullException(nameof(image));
    }

    public string Name { get; }
#nullable enable annotations
    public ComputeBuffer? Buffer { get; }
    public DeviceImage? Image { get; }
#nullable restore annotations
}

/// <summary>Optional GPU computation on a render context. Use the device and dispose its resources on the render thread.</summary>
public abstract class ComputeDevice
{
    private readonly HashSet<ComputeResource> resources = [];
    private bool disposed;

    protected ComputeDevice(IGraphicsDriver driver, string backend, string format, uint apiVersion, ComputeLimits limits)
    {
        Driver = driver;
        Backend = backend;
        Format = format;
        ApiVersion = apiVersion;
        Limits = limits;
    }

    protected internal IGraphicsDriver Driver { get; }
    protected internal string Backend { get; }
    protected internal string Format { get; }
    protected internal uint ApiVersion { get; }
    public ComputeLimits Limits { get; }

    protected internal virtual int ScoreShader(WindFxShader shader) =>
        shader.Backend.Equals(Backend, StringComparison.OrdinalIgnoreCase) &&
        shader.Format.Equals(Format, StringComparison.OrdinalIgnoreCase) ? 0 : -1;

    /// <summary>Creates a pipeline from a named compute pass in a compiled WindFX technique.</summary>
    public ComputePipeline CreatePipeline(WindFxDocument document, string passName, string techniqueName = "Default")
    {
        CheckThread();
        BclCompat.ThrowIfNull(document);
        BclCompat.ThrowIfNullOrEmpty(passName);
        BclCompat.ThrowIfNullOrEmpty(techniqueName);
        var technique = document.Techniques.FirstOrDefault(value => value.Name.Equals(techniqueName, StringComparison.OrdinalIgnoreCase));
        var pass = technique?.Passes.FirstOrDefault(value => value.Name.Equals(passName, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"WindFX has no pass '{techniqueName}/{passName}'.", nameof(passName));
        var shader = pass.Shaders.Where(value => value.Stage == WindFxShaderStage.Compute &&
            value.MinimumApiVersion <= ApiVersion && (value.MaximumApiVersion == 0 || value.MaximumApiVersion >= ApiVersion))
            .Select(value => (Shader: value, Score: ScoreShader(value)))
            .Where(item => item.Score >= 0)
            .OrderByDescending(item => item.Score).ThenByDescending(item => item.Shader.MinimumApiVersion)
            .Select(item => item.Shader)
            .FirstOrDefault() ?? throw new NotSupportedException($"No compute variant for '{techniqueName}/{passName}' on {Backend}.");

        if (shader.ThreadGroupSize is not { Length: 3 } size || !Fits(size[0], size[1], size[2], Limits.MaxWorkgroupSize) ||
            (ulong)size[0] * size[1] * size[2] > Limits.MaxThreadsPerWorkgroup)
            throw new NotSupportedException("The compute shader workgroup size exceeds the device limits.");

        var (native, release) = CreatePipelineCore(shader);
        return Track(new ComputePipeline(this, native, release, new(size[0], size[1], size[2]), shader.Parameters.ToArray()));
    }

    /// <summary>Creates a device buffer. Constant buffers use a multiple of 16 bytes. Storage buffers have a four-byte-aligned element stride.</summary>
    public ComputeBuffer CreateBuffer(ComputeBufferKind kind, int sizeInBytes, int stride = 0)
    {
        CheckThread();
        BclCompat.ThrowIfNegativeOrZero(sizeInBytes);
        switch (kind)
        {
            case ComputeBufferKind.Constant when stride == 0 && sizeInBytes % 16 == 0:
            case ComputeBufferKind.Storage when stride > 0 && stride % 4 == 0 && sizeInBytes % stride == 0:
                break;
            default:
                throw new ArgumentException("The buffer size or stride is invalid for its kind.", nameof(stride));
        }

        var (native, release) = CreateBufferCore(kind, sizeInBytes, stride);
        var memory = Driver.RenderDevice.Memory;
        memory.AccountBuffer(sizeInBytes);
        return Track(new ComputeBuffer(this, native, () =>
        {
            memory.AccountBuffer(-sizeInBytes);
            release();
        }, kind, sizeInBytes, stride));
    }

    public bool SupportsStorageImages => !disposed && SupportsStorageImagesCore;

    /// <summary>Creates a single-level RGBA8 UNORM image usable as compute storage and as a regular sampled image.</summary>
    public DeviceImage CreateStorageImage(int width, int height)
    {
        CheckThread();
        BclCompat.ThrowIfNegativeOrZero(width);
        BclCompat.ThrowIfNegativeOrZero(height);
        if (!SupportsStorageImagesCore)
            throw new NotSupportedException("The compute device does not support RGBA8 storage images.");
        return CreateStorageImageCore(width, height);
    }

    /// <summary>Replaces the entire buffer. The source is borrowed only during the call.</summary>
    public void WriteBuffer(ComputeBuffer buffer, ReadOnlySpan<byte> data)
    {
        CheckThread();
        ValidateBufferTransfer(buffer, data.Length);
        WriteBufferCore(buffer, data);
    }

    /// <summary>Reads the entire buffer in submission order. A backend may complete the read synchronously.
    /// The destination must remain valid until completion.</summary>
    public ValueTask ReadBufferAsync(ComputeBuffer buffer, Memory<byte> destination)
    {
        CheckThread();
        ValidateBufferTransfer(buffer, destination.Length);
        return ReadBufferCore(buffer, destination);
    }

    /// <summary>Creates reusable bindings for the pipeline. Bound resources must be alive when dispatched.</summary>
    public ComputeBindings CreateBindings(ComputePipeline pipeline, params ComputeBinding[] bindings)
    {
        CheckThread();
        ValidateResource(pipeline);
        BclCompat.ThrowIfNull(bindings);
        if (bindings.Length != pipeline.Parameters.Length)
            throw new ArgumentException("Supply one binding for each reflected compute parameter.", nameof(bindings));

        var resourcesByName = new Dictionary<string, ComputeBinding>(StringComparer.Ordinal);
        foreach (ComputeBinding binding in bindings)
            if (string.IsNullOrEmpty(binding.Name) || !resourcesByName.TryAdd(binding.Name, binding))
                throw new ArgumentException("Compute binding names must be nonempty and unique.", nameof(bindings));

        ComputeBinding[] ordered = new ComputeBinding[bindings.Length];
        for (int i = 0; i < ordered.Length; i++)
        {
            var parameter = pipeline.Parameters[i];
            if (!resourcesByName.TryGetValue(parameter.Name, out ordered[i]))
                throw new ArgumentException($"Missing compute binding '{parameter.Name}'.", nameof(bindings));
            ValidateBinding(parameter, ordered[i]);

            var bound = ordered[i];
            for (int previous = 0; previous < i; previous++)
            {
                var other = ordered[previous];
                if ((bound.Buffer != null && ReferenceEquals(bound.Buffer, other.Buffer) &&
                    (parameter.Type == WindFxParameterType.ReadWriteStorageBuffer || pipeline.Parameters[previous].Type == WindFxParameterType.ReadWriteStorageBuffer)) ||
                    (bound.Image != null && ReferenceEquals(bound.Image, other.Image)))
                    throw new ArgumentException($"Compute binding '{parameter.Name}' aliases a writable binding.", nameof(bindings));
            }
        }

        var (native, release) = CreateBindingsCore(pipeline, ordered);
        return Track(new ComputeBindings(this, native, release, pipeline, ordered));
    }

    /// <summary>Records a dispatch in render order. The dimensions are workgroup counts.</summary>
    public void Dispatch(ComputeBindings bindings, uint x, uint y = 1, uint z = 1)
    {
        CheckThread();
        ValidateResource(bindings);
        ValidateResource(bindings.Pipeline);
        if (!Fits(x, y, z, Limits.MaxDispatchGroups))
            throw new ArgumentOutOfRangeException(nameof(x), "Dispatch group counts must be nonzero and within the device limits.");

        for (int i = 0; i < bindings.Resources.Length; i++)
            ValidateBinding(bindings.Pipeline.Parameters[i], bindings.Resources[i]);
        DispatchCore(bindings, x, y, z);
    }

    private static bool Fits(uint x, uint y, uint z, ComputeGroupSize limit) =>
        x > 0 && x <= limit.X && y > 0 && y <= limit.Y && z > 0 && z <= limit.Z;

    private void ValidateBufferTransfer(ComputeBuffer buffer, int length)
    {
        ValidateResource(buffer);
        if (length != buffer.SizeInBytes)
            throw new ArgumentException("The transfer length must match the buffer size.");
    }

    private void ValidateBinding(WindFxShaderParameter parameter, ComputeBinding binding)
    {
        if (parameter.Type == WindFxParameterType.StorageImageRgba8)
        {
            if (binding.Image == null || !ReferenceEquals(binding.Image.GraphicsDriver, Driver))
                throw new ArgumentException($"'{parameter.Name}' requires a storage image from this device.");
            BclCompat.ThrowIfDisposed(binding.Image.IsDisposed, binding.Image);
            ValidateStorageImage(binding.Image);
            return;
        }

        var buffer = binding.Buffer ?? throw new ArgumentException($"'{parameter.Name}' requires a compute buffer.");
        ValidateResource(buffer);
        bool valid = parameter.Type == WindFxParameterType.ConstantBuffer
            ? buffer.Kind == ComputeBufferKind.Constant && buffer.SizeInBytes >= parameter.Size
            : buffer.Kind == ComputeBufferKind.Storage && buffer.Stride == parameter.Size;
        if (!valid)
            throw new ArgumentException($"The type or layout of '{parameter.Name}' does not match the shader.");
    }

    /// <summary>Returns this backend's handle for a live resource on its render thread.</summary>
    protected object GetNativeResource(ComputeResource resource)
    {
        CheckThread();
        ValidateResource(resource);
        return resource.Native;
    }

    protected ReadOnlySpan<WindFxShaderParameter> GetParameters(ComputePipeline pipeline)
    {
        ValidateResource(pipeline);
        return pipeline.Parameters;
    }

    protected ReadOnlySpan<ComputeBinding> GetResources(ComputeBindings bindings)
    {
        ValidateResource(bindings);
        return bindings.Resources;
    }

    private void ValidateResource(ComputeResource resource)
    {
        BclCompat.ThrowIfNull(resource);
        BclCompat.ThrowIfDisposed(resource.IsDisposed, resource);
        if (!ReferenceEquals(resource.Device, this))
            throw new ArgumentException("The compute resource belongs to a different device.", nameof(resource));
    }

    internal void CheckThread()
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if (!IsRenderThread)
            throw new InvalidOperationException("Compute operations must run on the render thread.");
    }

    private T Track<T>(T resource) where T : ComputeResource
    {
        resources.Add(resource);
        return resource;
    }

    internal void Release(ComputeResource resource)
    {
        CheckThread();
        resources.Remove(resource);
        resource.Release();
    }

    protected internal void DisposeResources()
    {
        foreach (var resource in resources)
            resource.Release();
        resources.Clear();
        disposed = true;
    }

    protected internal abstract bool IsRenderThread { get; }
    protected internal abstract bool SupportsStorageImagesCore { get; }
    protected internal abstract DeviceImage CreateStorageImageCore(int width, int height);
    protected internal abstract void ValidateStorageImage(DeviceImage image);
    protected internal abstract (object Native, Action Release) CreatePipelineCore(WindFxShader shader);
    protected internal abstract (object Native, Action Release) CreateBufferCore(ComputeBufferKind kind, int sizeInBytes, int stride);
    protected internal abstract (object Native, Action Release) CreateBindingsCore(ComputePipeline pipeline, ComputeBinding[] bindings);
    protected internal abstract void WriteBufferCore(ComputeBuffer buffer, ReadOnlySpan<byte> data);
    protected internal abstract ValueTask ReadBufferCore(ComputeBuffer buffer, Memory<byte> destination);
    protected internal abstract void DispatchCore(ComputeBindings bindings, uint x, uint y, uint z);
}

public abstract class ComputeResource : IDisposable
{
    private readonly Action release;

    internal ComputeResource(ComputeDevice device, object native, Action release)
    {
        Device = device;
        Native = native;
        this.release = release;
    }

    public ComputeDevice Device { get; }
    public bool IsDisposed { get; private set; }
    internal object Native { get; private set; }

    public void Dispose()
    {
        if (!IsDisposed)
            Device.Release(this);
    }

    internal void Release()
    {
        IsDisposed = true;
        Native = null;
        release?.Invoke();
    }
}

public sealed class ComputePipeline : ComputeResource
{
    internal ComputePipeline(ComputeDevice device, object native, Action release, ComputeGroupSize workgroupSize,
        WindFxShaderParameter[] parameters) : base(device, native, release)
    {
        WorkgroupSize = workgroupSize;
        Parameters = parameters;
    }

    public ComputeGroupSize WorkgroupSize { get; }
    internal WindFxShaderParameter[] Parameters { get; }
}

public sealed class ComputeBuffer : ComputeResource
{
    internal ComputeBuffer(ComputeDevice device, object native, Action release, ComputeBufferKind kind, int sizeInBytes, int stride)
        : base(device, native, release)
    {
        Kind = kind;
        SizeInBytes = sizeInBytes;
        Stride = stride;
    }

    public ComputeBufferKind Kind { get; }
    public int SizeInBytes { get; }
    public int Stride { get; }
}

public sealed class ComputeBindings : ComputeResource
{
    internal ComputeBindings(ComputeDevice device, object native, Action release, ComputePipeline pipeline, ComputeBinding[] resources)
        : base(device, native, release)
    {
        Pipeline = pipeline;
        Resources = resources;
    }

    public ComputePipeline Pipeline { get; }
    internal ComputeBinding[] Resources { get; }
}
