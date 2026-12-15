using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
#if !VISIONOS
using Foundation;
using global::Metal;
#endif

namespace WindEngine.Graphics.Metal;

public unsafe sealed partial class MetalGraphicsDriver
{
    private readonly MetalComputeDevice computeDevice;
    public ComputeDevice ComputeDevice => disposed ? null! : computeDevice;

    private void UploadComputeImage(MetalTexture texture, int x, int y, int width, int height, ReadOnlySpan<byte> rgba)
    {
        EndEncoder();
        EnsureCommandBuffer();
        int rowBytes = checked(width * 4);
        int pitch = Align(rowBytes, 256);
        int size = checked(pitch * height);
        using var upload = device.CreateBuffer((nuint)size, MTLResourceOptions.StorageModeShared)
            ?? throw new InvalidOperationException("Metal could not allocate a storage texture upload buffer.");
        var mapped = new Span<byte>((void*)upload.Contents, size);
        for (int row = 0; row < height; row++)
            rgba.Slice(row * rowBytes, rowBytes).CopyTo(mapped.Slice(row * pitch, rowBytes));
        using var blit = commandBuffer?.BlitCommandEncoder ?? throw new InvalidOperationException("Metal could not create a storage texture upload encoder.");
        try
        {
            blit.CopyFromBuffer(upload, 0, (nuint)pitch, (nuint)size, new MTLSize(width, height, 1),
                texture.Texture, 0, 0, new MTLOrigin(Math.Max(0, x), Math.Max(0, y), 0));
        }
        finally { blit.EndEncoding(); }
    }

    private void SubmitReadback(Action<IMTLBlitCommandEncoder> encode)
    {
        bool resumeFrame = commandBuffer != null;
        using IMTLCommandBuffer pending = commandBuffer ?? commandQueue.CommandBuffer()
            ?? throw new InvalidOperationException("Metal could not create a readback command buffer.");
        commandBuffer = null;
        try
        {
            using var blit = pending.BlitCommandEncoder
                ?? throw new InvalidOperationException("Metal could not create a readback encoder.");
            try { encode(blit); }
            finally { blit.EndEncoding(); }

            pending.Commit();
            pending.WaitUntilCompleted();
            if (pending.Status == MTLCommandBufferStatus.Error)
                throw new InvalidOperationException($"Metal readback failed: {pending.Error?.LocalizedDescription}");
        }
        finally
        {
            if (resumeFrame)
                commandBuffer = commandQueue.CommandBuffer()
                    ?? throw new InvalidOperationException("Metal could not resume the frame after readback.");
        }
    }

    private sealed class MetalComputeDevice(MetalGraphicsDriver driver) : ComputeDevice(driver, "metal", "msl", 200, GetLimits(driver.device))
    {
        private static ComputeLimits GetLimits(IMTLDevice device)
        {
            var size = device.MaxThreadsPerThreadgroup;
            return new(new((uint)size.Width, (uint)size.Height, (uint)size.Depth), (uint)size.Width,
                new(uint.MaxValue, uint.MaxValue, uint.MaxValue));
        }

        internal override bool IsRenderThread => NSThread.IsMain;
        internal override bool SupportsStorageImagesCore => true;

        internal override DeviceImage CreateStorageImageCore(int width, int height)
        {
            var texture = driver.TryCreateNativeTexture(width, height, false, MTLPixelFormat.RGBA8Unorm, storage: true)
                ?? throw new InvalidOperationException("Metal could not create a storage texture.");
            try { return new MetalDeviceImage(driver, texture); }
            catch { texture.Dispose(); throw; }
        }

        private MetalTexture GetStorageTexture(DeviceImage image)
        {
            if (image is not MetalDeviceImage { OwnsTexture: true, Texture: { IsStorage: true, IsDisposed: false } texture } owned ||
                !ReferenceEquals(owned.Owner, driver) || image.S != 0 || image.T != 0 ||
                image.Width != texture.Width || image.Height != texture.Height)
                throw new ArgumentException("Bind a complete storage image created by this compute device.", nameof(image));
            return texture;
        }

        internal override void ValidateStorageImage(DeviceImage image) => GetStorageTexture(image);

        internal override (object Native, Action Release) CreatePipelineCore(WindFxShader shader)
        {
            if (shader.CodeKind != WindFxShaderCodeKind.Source)
                throw new ArgumentException("Metal requires MSL compute source.", nameof(shader));
            var occupied = new HashSet<(bool, int)>();
            foreach (var parameter in shader.Parameters)
            {
                bool image = parameter.Type == WindFxParameterType.StorageImageRgba8;
                if (parameter.Space != 0 || parameter.Binding < 0 || (!image && parameter.Binding >= 31) ||
                    !occupied.Add((image, parameter.Binding)))
                    throw new NotSupportedException($"Invalid Metal compute slot for '{parameter.Name}'.");
            }
            using var options = new MTLCompileOptions();
            using var library = driver.device.CreateLibrary(shader.GetSourceText(), options, out var libraryError)
                ?? throw new InvalidOperationException($"Metal compute shader compilation failed: {libraryError?.LocalizedDescription}");
            using var function = library.CreateFunction(shader.EntryPoint)
                ?? throw new InvalidOperationException($"Metal compute entry '{shader.EntryPoint}' was not found.");
            var pipeline = driver.device.CreateComputePipelineState(function, out var pipelineError)
                ?? throw new InvalidOperationException($"Metal compute pipeline creation failed: {pipelineError?.LocalizedDescription}");
            uint[] group = shader.ThreadGroupSize;
            if ((ulong)group[0] * group[1] * group[2] > pipeline.MaxTotalThreadsPerThreadgroup)
            {
                pipeline.Dispose();
                throw new NotSupportedException("The workgroup exceeds the Metal pipeline's thread limit.");
            }

            return (pipeline, pipeline.Dispose);
        }

        internal override (object Native, Action Release) CreateBufferCore(ComputeBufferKind kind, int sizeInBytes, int stride)
        {
            var buffer = AllocateBuffer(sizeInBytes, MTLResourceOptions.StorageModePrivate);
            return (buffer, buffer.Dispose);
        }

        private IMTLBuffer AllocateBuffer(int size, MTLResourceOptions options) => driver.device.CreateBuffer((nuint)size, options)
            ?? throw new InvalidOperationException("Metal could not allocate a compute buffer.");

        internal override (object Native, Action Release) CreateBindingsCore(ComputePipeline pipeline, ComputeBinding[] bindings) => (null!, null!);

        private void FinishDraws()
        {
            driver.Flush(MetalFlushReason.DrawBoundary);
            driver.SubmitPendingDraws();
            driver.EndEncoder();
        }

        private IMTLCommandBuffer BeginCommands()
        {
            FinishDraws();
            driver.EnsureCommandBuffer();
            return driver.commandBuffer ?? throw new InvalidOperationException("Metal could not create a compute command buffer.");
        }

        internal override void WriteBufferCore(ComputeBuffer buffer, ReadOnlySpan<byte> data)
        {
            var commands = BeginCommands();
            using var upload = AllocateBuffer(data.Length, MTLResourceOptions.StorageModeShared);
            data.CopyTo(new Span<byte>((void*)upload.Contents, data.Length));
            using var blit = commands.BlitCommandEncoder ?? throw new InvalidOperationException("Metal could not create an upload encoder.");
            try { blit.CopyFromBuffer(upload, 0, (IMTLBuffer)buffer.Native, 0, (nuint)data.Length); }
            finally { blit.EndEncoding(); }
        }

        internal override ValueTask ReadBufferCore(ComputeBuffer buffer, Memory<byte> destination)
        {
            FinishDraws();
            using var readback = AllocateBuffer(destination.Length, MTLResourceOptions.StorageModeShared);
            driver.SubmitReadback(blit => blit.CopyFromBuffer((IMTLBuffer)buffer.Native, 0, readback, 0, (nuint)destination.Length));
            new ReadOnlySpan<byte>((void*)readback.Contents, destination.Length).CopyTo(destination.Span);
            return ValueTask.CompletedTask;
        }

        internal override void DispatchCore(ComputeBindings bindings, uint x, uint y, uint z)
        {
            var commands = BeginCommands();
            using var encoder = commands.ComputeCommandEncoder ?? throw new InvalidOperationException("Metal could not create a compute encoder.");
            try
            {
                encoder.SetComputePipelineState((IMTLComputePipelineState)bindings.Pipeline.Native);
                for (int i = 0; i < bindings.Resources.Length; i++)
                {
                    var resource = bindings.Resources[i];
                    nuint slot = (nuint)bindings.Pipeline.Parameters[i].Binding;
                    if (resource.Image != null)
                        encoder.SetTexture(GetStorageTexture(resource.Image).Texture, slot);
                    else
                        encoder.SetBuffer((IMTLBuffer)resource.Buffer.Native, 0, slot);
                }
                var group = bindings.Pipeline.WorkgroupSize;
                encoder.DispatchThreadgroups(new MTLSize((nint)x, (nint)y, (nint)z),
                    new MTLSize((nint)group.X, (nint)group.Y, (nint)group.Z));
            }
            finally { encoder.EndEncoding(); }
        }
    }
}
