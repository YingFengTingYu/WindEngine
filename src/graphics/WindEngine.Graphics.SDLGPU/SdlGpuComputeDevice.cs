using SDL;
using static SDL.SDL3;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Graphics.SDLGPU
{
    internal sealed unsafe class SdlGpuComputeDevice(SdlGpuGraphicsDriver driver)
        : ComputeDevice(driver, "sdlgpu", driver.Shaders.FormatName, 100, new(new(1024, 1024, 64), 1024, new(65535, 65535, 65535)))
    {
        protected internal override int ScoreShader(WindFxShader shader)
        {
            if (driver.Shaders.Matches(shader)) return 1;
            return shader.Backend.Equals("vulkan", StringComparison.OrdinalIgnoreCase) && shader.CodeKind == WindFxShaderCodeKind.Binary &&
                shader.Format.Equals("spirv", StringComparison.OrdinalIgnoreCase) ? 0 : -1;
        }

        protected internal override bool IsRenderThread => driver.IsRenderThread;
        protected internal override bool SupportsStorageImagesCore => SDL_GPUTextureSupportsFormat(driver.Device,
            SdlGpuGraphicsDriver.ColorFormat, SDL_GPUTextureType.SDL_GPU_TEXTURETYPE_2D, SdlGpuGraphicsDriver.StorageUsage);
        protected internal override DeviceImage CreateStorageImageCore(int width, int height) => driver.Allocate(width, height, storage: true);

        protected internal override void ValidateStorageImage(DeviceImage image)
        {
            if (image is not SdlGpuImage { Storage: true } || image.HasLock)
            {
                throw new ArgumentException("Expected an unlocked SDL GPU storage image.", nameof(image));
            }
        }

        protected internal override (object Native, Action Release) CreatePipelineCore(WindFxShader shader)
        {
            // SDL sets 0/1/2 hold read-only, writable and uniform resources respectively.
            // Writable textures precede writable buffers even if reflection lists them later.
            bool native = driver.Shaders.Matches(shader);
            uint[] sets = new uint[shader.Parameters.Count];
            uint[] bindings = new uint[sets.Length];
            uint[] counts = new uint[9];
            uint textureCount = (uint)shader.Parameters.Count(p => p.Type == WindFxParameterType.StorageImageRgba8);
            for (int i = 0; i < sets.Length; i++)
            {
                (sets[i], bindings[i]) = shader.Parameters[i].Type switch
                {
                    WindFxParameterType.StorageBuffer => (0u, counts[2]++),
                    WindFxParameterType.StorageImageRgba8 => (1u, counts[3]++),
                    WindFxParameterType.ReadWriteStorageBuffer => (1u, textureCount + counts[4]++),
                    WindFxParameterType.ConstantBuffer => (2u, counts[5]++),
                    _ => throw new NotSupportedException("Unsupported compute binding.")
                };
                if (native && (shader.Parameters[i].Space != sets[i] || shader.Parameters[i].Binding != bindings[i]))
                    throw new InvalidDataException($"Invalid SDL GPU binding for '{shader.Parameters[i].Name}'.");
            }
            if (counts[2] > 8 || counts[3] > 8 || counts[4] > 8 || counts[5] > 4)
            {
                throw new NotSupportedException("Too many SDL GPU compute bindings.");
            }

            shader.ThreadGroupSize.CopyTo(counts, 6);
            SDL_GPUComputePipeline* pipeline = driver.Shaders.Compute(shader, sets, bindings, counts);
            if (pipeline == null)
            {
                throw SdlGpuGraphicsDriver.Error("create compute pipeline");
            }

            return ((nint)pipeline, () => SDL_ReleaseGPUComputePipeline(driver.Device, pipeline));
        }

        protected internal override (object Native, Action Release) CreateBufferCore(ComputeBufferKind kind, int sizeInBytes, int stride)
        {
            if (kind == ComputeBufferKind.Constant)
            {
                if (sizeInBytes > 16384)
                {
                    throw new NotSupportedException("SDL GPU uniforms support up to 16 KiB.");
                }

                return (new byte[sizeInBytes], static () => { });
            }
            SDL_GPUBuffer* buffer = driver.CreateBuffer(SDL_GPUBufferUsageFlags.SDL_GPU_BUFFERUSAGE_COMPUTE_STORAGE_READ |
                SDL_GPUBufferUsageFlags.SDL_GPU_BUFFERUSAGE_COMPUTE_STORAGE_WRITE, sizeInBytes);
            return ((nint)buffer, () => SDL_ReleaseGPUBuffer(driver.Device, buffer));
        }

        protected internal override (object Native, Action Release) CreateBindingsCore(ComputePipeline pipeline, ComputeBinding[] bindings)
            => (null, null);

        protected internal override void WriteBufferCore(ComputeBuffer buffer, ReadOnlySpan<byte> data)
        {
            if (buffer.Native is byte[] constants)
            {
                data.CopyTo(constants);
            }
            else
            {
                driver.UploadBuffer((SDL_GPUBuffer*)(nint)buffer.Native, data, cycle: true);
            }
        }

        protected internal override ValueTask ReadBufferCore(ComputeBuffer buffer, Memory<byte> destination)
        {
            if (buffer.Native is byte[] constants)
            {
                constants.CopyTo(destination.Span);
            }
            else
            {
                driver.DownloadBuffer((SDL_GPUBuffer*)(nint)buffer.Native, destination.Span);
            }

            return ValueTask.CompletedTask;
        }

        protected internal override void DispatchCore(ComputeBindings bindings, uint x, uint y, uint z)
        {
            driver.FlushDraws();
            SDL_GPUBuffer** inputs = stackalloc SDL_GPUBuffer*[8];
            SDL_GPUStorageBufferReadWriteBinding* outputs = stackalloc SDL_GPUStorageBufferReadWriteBinding[8];
            SDL_GPUStorageTextureReadWriteBinding* textures = stackalloc SDL_GPUStorageTextureReadWriteBinding[8];
            uint reads = 0, writes = 0, images = 0, uniform = 0;
            for (int i = 0; i < bindings.Resources.Length; i++)
            {
                ComputeBinding resource = bindings.Resources[i];
                switch (bindings.Pipeline.Parameters[i].Type)
                {
                    case WindFxParameterType.ConstantBuffer:
                        byte[] constants = (byte[])resource.Buffer.Native;
                        fixed (byte* data = constants)
                            SDL_PushGPUComputeUniformData(driver.Commands, uniform++, (nint)data, (uint)constants.Length);
                        break;
                    case WindFxParameterType.StorageBuffer:
                        inputs[reads++] = (SDL_GPUBuffer*)(nint)resource.Buffer.Native;
                        break;
                    case WindFxParameterType.ReadWriteStorageBuffer:
                        outputs[writes++] = new() { buffer = (SDL_GPUBuffer*)(nint)resource.Buffer.Native };
                        break;
                    case WindFxParameterType.StorageImageRgba8:
                        textures[images++] = new() { texture = ((SdlGpuImage)resource.Image).Texture };
                        break;
                }
            }
            SDL_GPUComputePass* pass = SDL_BeginGPUComputePass(driver.Commands, textures, images, outputs, writes);
            if (pass == null)
            {
                throw SdlGpuGraphicsDriver.Error("begin compute pass");
            }

            SDL_BindGPUComputePipeline(pass, (SDL_GPUComputePipeline*)(nint)bindings.Pipeline.Native);
            if (reads > 0)
            {
                SDL_BindGPUComputeStorageBuffers(pass, 0, inputs, reads);
            }

            SDL_DispatchGPUCompute(pass, x, y, z);
            SDL_EndGPUComputePass(pass);
        }
    }
}
