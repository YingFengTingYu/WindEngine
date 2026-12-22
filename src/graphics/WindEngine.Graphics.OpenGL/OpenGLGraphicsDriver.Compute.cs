using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.OpenGL.Bindings;
using GL = WindEngine.Graphics.OpenGL.Bindings.OpenGLApi;

namespace WindEngine.Graphics.OpenGL;

public unsafe partial class OpenGLGraphicsDriver
{
    private const string ArbComputeShader = "GL_ARB_compute_shader";
    private const string ArbShaderStorageBufferObject = "GL_ARB_shader_storage_buffer_object";
    private readonly GLComputeDevice computeDevice;

    public ComputeDevice? ComputeDevice => disposed ? null : computeDevice;

    private GLComputeDevice CreateComputeDevice()
    {
        uint version = isOpenGLES ? RenderEffectApiVersion :
            (uint)(gl.GetInteger(GLEnum.MajorVersion) * 100 + gl.GetInteger(GLEnum.MinorVersion) * 10);
        bool useArbCompute = !isOpenGLES && version == 420 && IsExtensionPresent(ArbComputeShader);
        if ((useArbCompute || version >= (isOpenGLES ? 310u : 430u)) && gl.TryInitializeCompute())
        {
            // The ARB path can load existing WindFX variants targeting OpenGL 4.3.
            return new GLComputeDevice(this, useArbCompute ? 430u : version, useArbCompute);
        }
        return null;
    }

    private sealed class GLComputeDevice(OpenGLGraphicsDriver driver, uint version, bool useArbCompute)
        : ComputeDevice(driver, driver.isOpenGLES ? "opengles" : "opengl", driver.isOpenGLES ? "glsl-es" : "glsl",
            version, GetLimits(driver.gl))
    {
        private const GLEnum ShaderStorageBuffer = (GLEnum)0x90D2;
        private const GLEnum MaxStorageBufferBindings = (GLEnum)0x90DD;
        private const GLEnum MaxUniformBufferBindings = (GLEnum)0x8A2F;
        private const GLEnum MaxImageUnits = (GLEnum)0x8F38;
        private readonly int storageBindings = !useArbCompute || driver.IsExtensionPresent(ArbShaderStorageBufferObject)
            ? driver.gl.GetInteger(MaxStorageBufferBindings) : 0;
        private readonly int uniformBindings = driver.gl.GetInteger(MaxUniformBufferBindings);
        private readonly int imageBindings = driver.gl.GetInteger(MaxImageUnits);

        private static ComputeLimits GetLimits(GL gl) => new(GetSize(gl, (GLEnum)0x91BF), (uint)gl.GetInteger((GLEnum)0x90EB),
            GetSize(gl, (GLEnum)0x91BE));

        private static ComputeGroupSize GetSize(GL gl, GLEnum name) => new((uint)gl.GetComputeLimit(name, 0),
            (uint)gl.GetComputeLimit(name, 1), (uint)gl.GetComputeLimit(name, 2));

        protected internal override bool IsRenderThread => driver.host.IsRenderThread;
        protected internal override bool SupportsStorageImagesCore => imageBindings > 0;

        protected internal override DeviceImage CreateStorageImageCore(int width, int height)
        {
            if (width > driver.MaxAssetTextureWidth || height > driver.MaxAssetTextureWidth)
                throw new ArgumentOutOfRangeException(nameof(width), "Storage image exceeds the GL texture dimensions.");
            var texture = driver.CreateNativeTexture(width, height, false, GetRgbaUploadFormat(), storage: true);
            try { return new OpenGLDeviceImage(driver, texture); }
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

        protected internal override void ValidateStorageImage(DeviceImage image) => GetStorageTexture(image);

        protected internal override (object, Action) CreatePipelineCore(WindFxShader shader)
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
            uint compiled = driver.CompileShader((ShaderType)0x91B9, GetComputeShaderSource(shader));
            try
            {
                program = driver.gl.CreateProgram();
                driver.gl.AttachShader(program, compiled);
                driver.gl.LinkProgram(program);
                if (driver.gl.GetProgram(program, ProgramPropertyARB.LinkStatus) == 0)
                    throw new InvalidOperationException("GL compute pipeline link failed: " + driver.gl.GetProgramInfoLog(program));
                return (program, () => { if (!driver.contextLost) driver.gl.DeleteProgram(program); });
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

        private string GetComputeShaderSource(WindFxShader shader)
        {
            string source = shader.GetSourceText();
            const string coreHeader = "#version 430 core\n";
            if (useArbCompute && source.StartsWith(coreHeader, StringComparison.Ordinal))
            {
                string header = $"#version 420 core\n#extension {ArbComputeShader} : require\n";
                string body = source[coreHeader.Length..];
                if (storageBindings > 0)
                    header += $"#extension {ArbShaderStorageBufferObject} : require\n";
                else
                    body = body.Replace("layout(column_major) buffer;\n", "\n", StringComparison.Ordinal);
                return header + body;
            }

            return source;
        }

        protected internal override (object, Action) CreateBufferCore(ComputeBufferKind kind, int sizeInBytes, int stride)
        {
            if (kind == ComputeBufferKind.Storage && storageBindings == 0)
                throw new NotSupportedException("This OpenGL context does not support shader storage buffers.");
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
                return (buffer, () => { if (!driver.contextLost) driver.gl.DeleteBuffer(buffer); });
            driver.gl.DeleteBuffer(buffer);
            throw new InvalidOperationException($"OpenGL compute buffer allocation failed: {error}.");
        }

        protected internal override (object, Action) CreateBindingsCore(ComputePipeline pipeline, ComputeBinding[] bindings) => (null, null);

        protected internal override void WriteBufferCore(ComputeBuffer buffer, ReadOnlySpan<byte> data)
        {
            driver.SubmitPendingDraws();
            var target = BufferTarget(buffer.Kind);
            driver.gl.BindBuffer(target, (uint)buffer.Native);
            fixed (byte* source = &BclCompat.PinReadOnly(data))
                driver.gl.BufferSubData(target, 0, (nuint)data.Length, source);
            driver.gl.BindBuffer(target, 0);
        }

        protected internal override ValueTask ReadBufferCore(ComputeBuffer buffer, Memory<byte> destination)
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
                return BclCompat.CompletedValueTask;
            }
            finally { driver.gl.BindBuffer(target, 0); }
        }

        protected internal override void DispatchCore(ComputeBindings bindings, uint x, uint y, uint z)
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
            driver.gl.ComputeMemoryBarrier(storageBindings > 0);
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
