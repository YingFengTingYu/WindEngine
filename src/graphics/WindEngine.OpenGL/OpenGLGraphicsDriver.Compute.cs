using WindEngine.OpenGLBindings;
using GL = WindEngine.OpenGLBindings.OpenGLApi;

namespace WindEngine;

public unsafe partial class OpenGLGraphicsDriver
{
    private readonly GLComputeDevice computeDevice;

    public ComputeDevice ComputeDevice => disposed ? null : computeDevice;

    private sealed class GLComputeDevice(OpenGLGraphicsDriver driver, uint version)
        : ComputeDevice(driver, driver.isOpenGLES ? "opengles" : "opengl", driver.isOpenGLES ? "glsl-es" : "glsl",
            version, GetLimits(driver.gl))
    {
        private const GLEnum ShaderStorageBuffer = (GLEnum)0x90D2;
        private const GLEnum MaxStorageBufferBindings = (GLEnum)0x90DD;
        private const GLEnum MaxUniformBufferBindings = (GLEnum)0x8A2F;
        private const GLEnum MaxImageUnits = (GLEnum)0x8F38;
        private readonly int storageBindings = driver.gl.GetInteger(MaxStorageBufferBindings);
        private readonly int uniformBindings = driver.gl.GetInteger(MaxUniformBufferBindings);
        private readonly int imageBindings = driver.gl.GetInteger(MaxImageUnits);

        private static ComputeLimits GetLimits(GL gl) => new(GetSize(gl, (GLEnum)0x91BF), (uint)gl.GetInteger((GLEnum)0x90EB),
            GetSize(gl, (GLEnum)0x91BE));

        private static ComputeGroupSize GetSize(GL gl, GLEnum name) => new((uint)gl.GetComputeLimit(name, 0),
            (uint)gl.GetComputeLimit(name, 1), (uint)gl.GetComputeLimit(name, 2));

        internal override bool IsRenderThread => driver.host.IsRenderThread;
        internal override bool SupportsStorageImagesCore => imageBindings > 0;

        internal override DeviceImage CreateStorageImageCore(int width, int height)
        {
            if (width > driver.MaxAssetTextureWidth || height > driver.MaxAssetTextureWidth)
                throw new ArgumentOutOfRangeException(nameof(width), "Storage image exceeds the GL texture dimensions.");
            var texture = driver.CreateNativeTexture(width, height, false, GetRgbaUploadFormat(), storage: true);
            try { return new OpenGLDeviceImage(driver, texture, true, 0, 0, width, height); }
            catch { texture.Dispose(); throw; }
        }

        private OpenGLTexture GetStorageTexture(DeviceImage image)
        {
            if (image is not OpenGLDeviceImage { OwnsTexture: true, Texture: { IsStorage: true, IsDisposed: false } texture } ||
                !ReferenceEquals(texture.Owner, driver) || image.S != 0 || image.T != 0 ||
                image.Width != texture.Width || image.Height != texture.Height)
                throw new ArgumentException("Bind a complete storage image created by this compute device.", nameof(image));
            return texture;
        }

        internal override void ValidateStorageImage(DeviceImage image) => GetStorageTexture(image);

        internal override (object, Action) CreatePipelineCore(WindFxShader shader)
        {
            if (shader.CodeKind != WindFxShaderCodeKind.Source)
                throw new ArgumentException("OpenGL requires GLSL compute source.", nameof(shader));

            var occupied = new HashSet<(WindFxParameterType, int)>();
            foreach (var parameter in shader.Parameters)
            {
                var kind = parameter.Type == WindFxParameterType.ReadWriteStorageBuffer ? WindFxParameterType.StorageBuffer : parameter.Type;
                int slots = kind switch
                {
                    WindFxParameterType.ConstantBuffer => uniformBindings,
                    WindFxParameterType.StorageBuffer => storageBindings,
                    WindFxParameterType.StorageImageRgba8 => imageBindings,
                    _ => 0
                };
                if (parameter.Space != 0 || parameter.Binding < 0 || parameter.Binding >= slots || !occupied.Add((kind, parameter.Binding)))
                    throw new NotSupportedException($"Invalid GL compute slot for '{parameter.Name}'.");
            }

            uint program = 0;
            uint compiled = driver.CompileShader((ShaderType)0x91B9, shader.GetSourceText());
            try
            {
                program = driver.gl.CreateProgram();
                driver.gl.AttachShader(program, compiled);
                driver.gl.LinkProgram(program);
                if (driver.gl.GetProgram(program, ProgramPropertyARB.LinkStatus) == 0)
                    throw new InvalidOperationException("GL compute pipeline link failed: " + driver.gl.GetProgramInfoLog(program));
                return (program, () => driver.gl.DeleteProgram(program));
            }
            catch
            {
                if (program != 0) driver.gl.DeleteProgram(program);
                throw;
            }
            finally
            {
                driver.gl.DeleteShader(compiled);
            }
        }

        internal override (object, Action) CreateBufferCore(ComputeBufferKind kind, int sizeInBytes, int stride)
        {
            var target = BufferTarget(kind);
            int limit = driver.gl.GetInteger(kind == ComputeBufferKind.Constant ? (GLEnum)0x8A30 : (GLEnum)0x90DE);
            if (sizeInBytes > limit)
                throw new ArgumentOutOfRangeException(nameof(sizeInBytes), "The buffer exceeds the GL block size.");
            uint buffer = driver.gl.GenBuffer();
            driver.gl.BindBuffer(target, buffer);
            driver.gl.BufferData(target, (nuint)sizeInBytes, null, GLEnum.DynamicDraw);
            driver.gl.BindBuffer(target, 0);
            GLEnum error = driver.gl.GetError();
            if (error == 0)
                return (buffer, () => driver.gl.DeleteBuffer(buffer));
            driver.gl.DeleteBuffer(buffer);
            throw new InvalidOperationException($"OpenGL compute buffer allocation failed: {error}.");
        }

        internal override (object, Action) CreateBindingsCore(ComputePipeline pipeline, ComputeBinding[] bindings) => (null, null);

        internal override void WriteBufferCore(ComputeBuffer buffer, ReadOnlySpan<byte> data)
        {
            driver.SubmitPendingDraws();
            var target = BufferTarget(buffer.Kind);
            driver.gl.BindBuffer(target, (uint)buffer.Native);
            fixed (byte* source = data)
                driver.gl.BufferSubData(target, 0, (nuint)data.Length, source);
            driver.gl.BindBuffer(target, 0);
        }

        internal override ValueTask ReadBufferCore(ComputeBuffer buffer, Memory<byte> destination)
        {
            driver.SubmitPendingDraws();
            var target = BufferTarget(buffer.Kind);
            driver.gl.BindBuffer(target, (uint)buffer.Native);
            try
            {
                void* data = driver.gl.MapBufferForRead(target, buffer.SizeInBytes);
                if (data == null)
                    throw new InvalidOperationException($"OpenGL could not map the compute buffer: {driver.gl.GetError()}.");
                try { new ReadOnlySpan<byte>(data, buffer.SizeInBytes).CopyTo(destination.Span); }
                finally
                {
                    if (!driver.gl.UnmapBuffer(target))
                        throw new InvalidOperationException("OpenGL reported invalid mapped compute buffer contents.");
                }
                return ValueTask.CompletedTask;
            }
            finally { driver.gl.BindBuffer(target, 0); }
        }

        internal override void DispatchCore(ComputeBindings bindings, uint x, uint y, uint z)
        {
            driver.SubmitPendingDraws();
            driver.UseProgram((uint)bindings.Pipeline.Native);
            var parameters = bindings.Pipeline.Parameters;
            for (int i = 0; i < parameters.Length; i++)
            {
                var parameter = parameters[i];
                var resource = bindings.Resources[i];
                if (resource.Image != null)
                    driver.gl.BindComputeImage((uint)parameter.Binding, GetStorageTexture(resource.Image).TextureId);
                else
                    driver.gl.BindBufferBase(BufferTarget(resource.Buffer.Kind), (uint)parameter.Binding, (uint)resource.Buffer.Native);
            }
            driver.gl.DispatchCompute(x, y, z);
            driver.gl.ComputeMemoryBarrier();
            for (int i = 0; i < parameters.Length; i++)
            {
                uint slot = (uint)parameters[i].Binding;
                var resource = bindings.Resources[i];
                if (resource.Image != null)
                    driver.gl.BindComputeImage(slot, 0);
                else
                    driver.gl.BindBufferBase(BufferTarget(resource.Buffer.Kind), slot, 0);
            }
            if (driver.renderEffectConstantBuffer != 0)
                driver.gl.BindBufferBase(GLEnum.UniformBuffer, 1, driver.renderEffectConstantBuffer);
            driver.UseProgram(driver.program);
        }

        private static GLEnum BufferTarget(ComputeBufferKind kind) =>
            kind == ComputeBufferKind.Constant ? GLEnum.UniformBuffer : ShaderStorageBuffer;
    }
}
