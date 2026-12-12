using System.Runtime.InteropServices;
using System.Text;

namespace WindEngine.Graphics.OpenGL.Bindings
{
    /// <summary>
    /// WindEngine 使用的 GL/GLES 入口。上下文和原生库始终由宿主管理。
    /// unmanaged 使用平台默认 ABI：Windows x86 为 stdcall，其他目标采用各自原生 ABI。
    /// 不抑制 GC transition：驱动调用可能等待 GPU 或执行阻塞工作。
    /// </summary>
    public sealed unsafe partial class OpenGLApi : IDisposable
    {
        private readonly Func<string, nint> getProcAddress;
        private HashSet<string> extensions;
        private readonly delegate* unmanaged<uint, uint, void> pAttachShader;
        private readonly delegate* unmanaged<GLEnum, uint, void> pBindBuffer;
        private readonly delegate* unmanaged<GLEnum, uint, void> pBindFramebuffer;
        private readonly delegate* unmanaged<GLEnum, uint, void> pBindTexture;
        private readonly delegate* unmanaged<GLEnum, GLEnum, GLEnum, GLEnum, void> pBlendFuncSeparate;
        private readonly delegate* unmanaged<GLEnum, nuint, void*, GLEnum, void> pBufferData;
        private readonly delegate* unmanaged<GLEnum, nint, nuint, void*, void> pBufferSubData;
        private readonly delegate* unmanaged<GLEnum, GLEnum> pCheckFramebufferStatus;
        private readonly delegate* unmanaged<ClearBufferMask, void> pClear;
        private readonly delegate* unmanaged<float, float, float, float, void> pClearColor;
        private readonly delegate* unmanaged<uint, void> pCompileShader;
        private readonly delegate* unmanaged<GLEnum, int, InternalFormat, uint, uint, int, uint, void*, void> pCompressedTexImage2D;
        private readonly delegate* unmanaged<GLEnum, int, int, int, uint, uint, InternalFormat, uint, void*, void> pCompressedTexSubImage2D;
        private readonly delegate* unmanaged<uint> pCreateProgram;
        private readonly delegate* unmanaged<ShaderType, uint> pCreateShader;
        private readonly delegate* unmanaged<uint, void> pDeleteProgram;
        private readonly delegate* unmanaged<uint, void> pDeleteShader;
        private readonly delegate* unmanaged<uint, void> pUseProgram;
        private readonly delegate* unmanaged<uint, void> pLinkProgram;
        private readonly delegate* unmanaged<EnableCap, void> pDisable;
        private readonly delegate* unmanaged<EnableCap, void> pEnable;
        private readonly delegate* unmanaged<PrimitiveType, int, uint, void> pDrawArrays;
        private readonly delegate* unmanaged<PrimitiveType, uint, DrawElementsType, void*, void> pDrawElements;
        private readonly delegate* unmanaged<uint, void> pEnableVertexAttribArray;
        private readonly delegate* unmanaged<uint, void> pDisableVertexAttribArray;
        private readonly delegate* unmanaged<GLEnum, GLEnum, GLEnum, uint, int, void> pFramebufferTexture2D;
        private readonly delegate* unmanaged<GLEnum> pGetError;
        private readonly delegate* unmanaged<PixelStoreParameter, int, void> pPixelStorei;
        private readonly delegate* unmanaged<int, int, uint, uint, PixelFormat, PixelType, void*, void> pReadPixels;
        private readonly delegate* unmanaged<int, int, uint, uint, void> pScissor;
        private readonly delegate* unmanaged<int, int, uint, uint, void> pViewport;
        private readonly delegate* unmanaged<GLEnum, int, InternalFormat, uint, uint, int, PixelFormat, PixelType, void*, void> pTexImage2D;
        private readonly delegate* unmanaged<GLEnum, int, int, int, uint, uint, PixelFormat, PixelType, void*, void> pTexSubImage2D;
        private readonly delegate* unmanaged<GLEnum, GLEnum, int, void> pTexParameteri;
        private readonly delegate* unmanaged<int, int, void> pUniform1i;
        private readonly delegate* unmanaged<int, float, void> pUniform1f;
        private readonly delegate* unmanaged<int, float, float, void> pUniform2f;
        private readonly delegate* unmanaged<int, float, float, float, void> pUniform3f;
        private readonly delegate* unmanaged<int, float, float, float, float, void> pUniform4f;
        private delegate* unmanaged<GLEnum, uint, uint, void> pBindBufferBase;
        private delegate* unmanaged<uint, uint, uint, void> pUniformBlockBinding;
        private delegate* unmanaged<uint, void> pBindVertexArray;
        private delegate* unmanaged<PrimitiveType, uint, DrawElementsType, void*, int, void> pDrawElementsBaseVertex;
        private readonly delegate* unmanaged<int, uint*, void> pGenBuffers;
        private readonly delegate* unmanaged<int, uint*, void> pDeleteBuffers;
        private readonly delegate* unmanaged<int, uint*, void> pGenTextures;
        private readonly delegate* unmanaged<int, uint*, void> pDeleteTextures;
        private readonly delegate* unmanaged<int, uint*, void> pGenFramebuffers;
        private readonly delegate* unmanaged<int, uint*, void> pDeleteFramebuffers;
        private delegate* unmanaged<int, uint*, void> pGenVertexArrays;
        private delegate* unmanaged<int, uint*, void> pDeleteVertexArrays;
        private readonly delegate* unmanaged<GLEnum, int*, void> pGetIntegerv;
        private readonly delegate* unmanaged<uint, ProgramPropertyARB, int*, void> pGetProgramiv;
        private readonly delegate* unmanaged<uint, ShaderParameterName, int*, void> pGetShaderiv;
        private readonly delegate* unmanaged<StringName, byte*> pGetString;
        private delegate* unmanaged<StringName, uint, byte*> pGetStringi;
        private readonly delegate* unmanaged<uint, byte*, int> pGetUniformLocation;
        private readonly delegate* unmanaged<uint, uint, byte*, void> pBindAttribLocation;
        private readonly delegate* unmanaged<uint, int, byte**, int*, void> pShaderSource;
        private readonly delegate* unmanaged<uint, int, int*, byte*, void> pGetProgramInfoLog;
        private readonly delegate* unmanaged<uint, int, int*, byte*, void> pGetShaderInfoLog;
        private readonly delegate* unmanaged<uint, int, VertexAttribPointerType, byte, uint, void*, void> pVertexAttribPointer;
        private readonly delegate* unmanaged<int, uint, byte, float*, void> pUniformMatrix4fv;
        private readonly delegate* unmanaged<byte, void> pDepthMask;
        private delegate* unmanaged<double, void> pClearDepth;
        private delegate* unmanaged<float, void> pClearDepthf;
        private readonly delegate* unmanaged<int, uint*, void> pGenRenderbuffers;
        private readonly delegate* unmanaged<int, uint*, void> pDeleteRenderbuffers;
        private readonly delegate* unmanaged<GLEnum, uint, void> pBindRenderbuffer;
        private readonly delegate* unmanaged<GLEnum, GLEnum, int, int, void> pRenderbufferStorage;
        private readonly delegate* unmanaged<GLEnum, GLEnum, GLEnum, uint, void> pFramebufferRenderbuffer;
        private delegate* unmanaged<GLEnum, int, GLEnum, int, int, void> renderbufferStorageMultisample;
        private delegate* unmanaged<GLEnum, GLEnum, int*, void> getRenderbufferParameter;
        private delegate* unmanaged<int, int, int, int, int, int, int, int, ClearBufferMask, GLEnum, void> blitFramebuffer;
        private OpenGLApi(Func<string, nint> getProcAddress)
        {
            this.getProcAddress = getProcAddress ?? throw new ArgumentNullException(nameof(getProcAddress));
            pAttachShader = (delegate* unmanaged<uint, uint, void>)Resolve("glAttachShader");
            pBindBuffer = (delegate* unmanaged<GLEnum, uint, void>)Resolve("glBindBuffer");
            pBindFramebuffer = (delegate* unmanaged<GLEnum, uint, void>)Resolve("glBindFramebuffer");
            pBindTexture = (delegate* unmanaged<GLEnum, uint, void>)Resolve("glBindTexture");
            pDepthMask = (delegate* unmanaged<byte, void>)Resolve("glDepthMask");
            pBlendFuncSeparate = (delegate* unmanaged<GLEnum, GLEnum, GLEnum, GLEnum, void>)Resolve("glBlendFuncSeparate");
            pBufferData = (delegate* unmanaged<GLEnum, nuint, void*, GLEnum, void>)Resolve("glBufferData");
            pBufferSubData = (delegate* unmanaged<GLEnum, nint, nuint, void*, void>)Resolve("glBufferSubData");
            pCheckFramebufferStatus = (delegate* unmanaged<GLEnum, GLEnum>)Resolve("glCheckFramebufferStatus");
            pClear = (delegate* unmanaged<ClearBufferMask, void>)Resolve("glClear");
            pGenRenderbuffers = (delegate* unmanaged<int, uint*, void>)Resolve("glGenRenderbuffers");
            pDeleteRenderbuffers = (delegate* unmanaged<int, uint*, void>)Resolve("glDeleteRenderbuffers");
            pBindRenderbuffer = (delegate* unmanaged<GLEnum, uint, void>)Resolve("glBindRenderbuffer");
            pRenderbufferStorage = (delegate* unmanaged<GLEnum, GLEnum, int, int, void>)Resolve("glRenderbufferStorage");
            pFramebufferRenderbuffer = (delegate* unmanaged<GLEnum, GLEnum, GLEnum, uint, void>)Resolve("glFramebufferRenderbuffer");
            pClearColor = (delegate* unmanaged<float, float, float, float, void>)Resolve("glClearColor");
            pCompileShader = (delegate* unmanaged<uint, void>)Resolve("glCompileShader");
            pCompressedTexImage2D = (delegate* unmanaged<GLEnum, int, InternalFormat, uint, uint, int, uint, void*, void>)Resolve("glCompressedTexImage2D");
            pCompressedTexSubImage2D = (delegate* unmanaged<GLEnum, int, int, int, uint, uint, InternalFormat, uint, void*, void>)Resolve("glCompressedTexSubImage2D");
            pCreateProgram = (delegate* unmanaged<uint>)Resolve("glCreateProgram");
            pCreateShader = (delegate* unmanaged<ShaderType, uint>)Resolve("glCreateShader");
            pDeleteProgram = (delegate* unmanaged<uint, void>)Resolve("glDeleteProgram");
            pDeleteShader = (delegate* unmanaged<uint, void>)Resolve("glDeleteShader");
            pUseProgram = (delegate* unmanaged<uint, void>)Resolve("glUseProgram");
            pLinkProgram = (delegate* unmanaged<uint, void>)Resolve("glLinkProgram");
            pDisable = (delegate* unmanaged<EnableCap, void>)Resolve("glDisable");
            pEnable = (delegate* unmanaged<EnableCap, void>)Resolve("glEnable");
            pDrawArrays = (delegate* unmanaged<PrimitiveType, int, uint, void>)Resolve("glDrawArrays");
            pDrawElements = (delegate* unmanaged<PrimitiveType, uint, DrawElementsType, void*, void>)Resolve("glDrawElements");
            pEnableVertexAttribArray = (delegate* unmanaged<uint, void>)Resolve("glEnableVertexAttribArray");
            pDisableVertexAttribArray = (delegate* unmanaged<uint, void>)Resolve("glDisableVertexAttribArray");
            pFramebufferTexture2D = (delegate* unmanaged<GLEnum, GLEnum, GLEnum, uint, int, void>)Resolve("glFramebufferTexture2D");
            pGetError = (delegate* unmanaged<GLEnum>)Resolve("glGetError");
            pPixelStorei = (delegate* unmanaged<PixelStoreParameter, int, void>)Resolve("glPixelStorei");
            pReadPixels = (delegate* unmanaged<int, int, uint, uint, PixelFormat, PixelType, void*, void>)Resolve("glReadPixels");
            pScissor = (delegate* unmanaged<int, int, uint, uint, void>)Resolve("glScissor");
            pViewport = (delegate* unmanaged<int, int, uint, uint, void>)Resolve("glViewport");
            pTexImage2D = (delegate* unmanaged<GLEnum, int, InternalFormat, uint, uint, int, PixelFormat, PixelType, void*, void>)Resolve("glTexImage2D");
            pTexSubImage2D = (delegate* unmanaged<GLEnum, int, int, int, uint, uint, PixelFormat, PixelType, void*, void>)Resolve("glTexSubImage2D");
            pTexParameteri = (delegate* unmanaged<GLEnum, GLEnum, int, void>)Resolve("glTexParameteri");
            pUniform1i = (delegate* unmanaged<int, int, void>)Resolve("glUniform1i");
            pUniform1f = (delegate* unmanaged<int, float, void>)Resolve("glUniform1f");
            pUniform2f = (delegate* unmanaged<int, float, float, void>)Resolve("glUniform2f");
            pUniform3f = (delegate* unmanaged<int, float, float, float, void>)Resolve("glUniform3f");
            pUniform4f = (delegate* unmanaged<int, float, float, float, float, void>)Resolve("glUniform4f");
            pGenBuffers = (delegate* unmanaged<int, uint*, void>)Resolve("glGenBuffers");
            pDeleteBuffers = (delegate* unmanaged<int, uint*, void>)Resolve("glDeleteBuffers");
            pGenTextures = (delegate* unmanaged<int, uint*, void>)Resolve("glGenTextures");
            pDeleteTextures = (delegate* unmanaged<int, uint*, void>)Resolve("glDeleteTextures");
            pGenFramebuffers = (delegate* unmanaged<int, uint*, void>)Resolve("glGenFramebuffers");
            pDeleteFramebuffers = (delegate* unmanaged<int, uint*, void>)Resolve("glDeleteFramebuffers");
            pGetIntegerv = (delegate* unmanaged<GLEnum, int*, void>)Resolve("glGetIntegerv");
            pGetProgramiv = (delegate* unmanaged<uint, ProgramPropertyARB, int*, void>)Resolve("glGetProgramiv");
            pGetShaderiv = (delegate* unmanaged<uint, ShaderParameterName, int*, void>)Resolve("glGetShaderiv");
            pGetString = (delegate* unmanaged<StringName, byte*>)Resolve("glGetString");
            pGetUniformLocation = (delegate* unmanaged<uint, byte*, int>)Resolve("glGetUniformLocation");
            pBindAttribLocation = (delegate* unmanaged<uint, uint, byte*, void>)Resolve("glBindAttribLocation");
            pShaderSource = (delegate* unmanaged<uint, int, byte**, int*, void>)Resolve("glShaderSource");
            pGetProgramInfoLog = (delegate* unmanaged<uint, int, int*, byte*, void>)Resolve("glGetProgramInfoLog");
            pGetShaderInfoLog = (delegate* unmanaged<uint, int, int*, byte*, void>)Resolve("glGetShaderInfoLog");
            pVertexAttribPointer = (delegate* unmanaged<uint, int, VertexAttribPointerType, byte, uint, void*, void>)Resolve("glVertexAttribPointer");
            pUniformMatrix4fv = (delegate* unmanaged<int, uint, byte, float*, void>)Resolve("glUniformMatrix4fv");
        }

        public static OpenGLApi GetApi(Func<string, nint> getProcAddress)
        {
            return new OpenGLApi(getProcAddress);
        }

        internal void InitializeProfile(bool openGLES, uint apiVersion)
        {
            if (openGLES)
                pClearDepthf = (delegate* unmanaged<float, void>)Resolve("glClearDepthf");
            else
                pClearDepth = (delegate* unmanaged<double, void>)Resolve("glClearDepth");

            // ES2 宿主可能在查询不存在的入口时抛异常，不能预先加载 ES3 / 桌面专用入口。
            if (apiVersion >= 300)
            {
                pBindBufferBase = (delegate* unmanaged<GLEnum, uint, uint, void>)Resolve("glBindBufferBase");
                pUniformBlockBinding = (delegate* unmanaged<uint, uint, uint, void>)Resolve("glUniformBlockBinding");
                pGetStringi = (delegate* unmanaged<StringName, uint, byte*>)Resolve("glGetStringi");
            }

            if (!openGLES)
            {
                pBindVertexArray = (delegate* unmanaged<uint, void>)Resolve("glBindVertexArray");
                pDrawElementsBaseVertex = (delegate* unmanaged<PrimitiveType, uint, DrawElementsType, void*, int, void>)Resolve("glDrawElementsBaseVertex");
                pGenVertexArrays = (delegate* unmanaged<int, uint*, void>)Resolve("glGenVertexArrays");
                pDeleteVertexArrays = (delegate* unmanaged<int, uint*, void>)Resolve("glDeleteVertexArrays");
            }
        }

        private delegate* unmanaged<PrimitiveType, uint, DrawElementsType, void*, uint, void> drawIndexedInstances;

        internal bool LoadMultisampleFunctions(string suffix)
        {
            if (blitFramebuffer != null) return true;
            try
            {
                renderbufferStorageMultisample = (delegate* unmanaged<GLEnum, int, GLEnum, int, int, void>)Resolve("glRenderbufferStorageMultisample" + suffix);
                getRenderbufferParameter = (delegate* unmanaged<GLEnum, GLEnum, int*, void>)Resolve("glGetRenderbufferParameteriv");
                blitFramebuffer = (delegate* unmanaged<int, int, int, int, int, int, int, int, ClearBufferMask, GLEnum, void>)Resolve("glBlitFramebuffer" + suffix);
                return true;
            }
            catch (EntryPointNotFoundException) { return false; }
            catch (MissingMethodException) { return false; }
        }

        internal int AllocateMultisampleBuffer(GLEnum format, int samples, int width, int height)
        {
            renderbufferStorageMultisample(GLEnum.Renderbuffer, samples, format, width, height);
            int actualSamples = 0;
            getRenderbufferParameter(GLEnum.Renderbuffer, GLEnum.RenderbufferSamples, &actualSamples);
            return actualSamples;
        }

        internal void AttachColorBuffer(uint buffer) =>
            pFramebufferRenderbuffer(GLEnum.Framebuffer, GLEnum.ColorAttachment0, GLEnum.Renderbuffer, buffer);

        internal void ResolveColor(int width, int height) =>
            blitFramebuffer(0, 0, width, height, 0, 0, width, height, ClearBufferMask.ColorBufferBit, (GLEnum)0x2600); // GL_NEAREST
        internal void DrawElementsInstanced(PrimitiveType primitive, uint count, DrawElementsType type, uint instances)
        {
            if (drawIndexedInstances == null) drawIndexedInstances = (delegate* unmanaged<PrimitiveType, uint, DrawElementsType, void*, uint, void>)Resolve("glDrawElementsInstanced");
            drawIndexedInstances(primitive, count, type, null, instances);
        }
        private delegate* unmanaged<uint, void> activeTexture;
        private delegate* unmanaged<int, uint*, void> drawBuffers;
        internal void ActiveTexture(int unit)
        {
            if (activeTexture == null) activeTexture = (delegate* unmanaged<uint, void>)Resolve("glActiveTexture");
            activeTexture(0x84c0u + (uint)unit);
        }
        internal void DrawBuffers(ReadOnlySpan<uint> attachments, bool extension)
        {
            if (drawBuffers == null) drawBuffers = (delegate* unmanaged<int, uint*, void>)Resolve(extension ? "glDrawBuffersEXT" : "glDrawBuffers");
            fixed (uint* data = attachments) drawBuffers(attachments.Length, data);
        }

        private nint Resolve(string name)
        {
            nint address = getProcAddress(name);
            if (address == 0 || address == 1 || address == 2 || address == 3 || address == -1)
            {
                throw new MissingMethodException($"OpenGL entry point '{name}' is unavailable.");
            }

            return address;
        }

        public void Dispose()
        {
            // 这里只持有宿主借出的函数指针；不能销毁上下文或卸载宿主的库。
        }

        public void AttachShader(uint program, uint shader) => pAttachShader(program, shader);
        public void BindBuffer(GLEnum target, uint value) => pBindBuffer(target, value);
        public void BindFramebuffer(GLEnum target, uint value) => pBindFramebuffer(target, value);
        public void BindTexture(GLEnum target, uint value) => pBindTexture(target, value);
        public void DepthMask(bool write) => pDepthMask(write ? (byte)1 : (byte)0);
        public void BlendFuncSeparate(GLEnum sourceRgb, GLEnum destinationRgb, GLEnum sourceAlpha, GLEnum destinationAlpha) => pBlendFuncSeparate(sourceRgb, destinationRgb, sourceAlpha, destinationAlpha);
        public void BufferData(GLEnum target, nuint size, void* data, GLEnum usage) => pBufferData(target, size, data, usage);
        public void BufferSubData(GLEnum target, nint offset, nuint size, void* data) => pBufferSubData(target, offset, size, data);
        public GLEnum CheckFramebufferStatus(GLEnum target) => pCheckFramebufferStatus(target);
        public void Clear(ClearBufferMask mask) => pClear(mask);
        public void ClearDepth(float depth)
        {
            if (pClearDepthf != null) pClearDepthf(depth);
            else pClearDepth(depth);
        }

        public uint GenRenderbuffer()
        {
            uint id = 0;
            pGenRenderbuffers(1, &id);
            return id;
        }

        public void DeleteRenderbuffer(uint id) => pDeleteRenderbuffers(1, &id);
        public void BindRenderbuffer(uint id) => pBindRenderbuffer(GLEnum.Renderbuffer, id);
        public void AllocateDepth(GLEnum format, int width, int height) => pRenderbufferStorage(GLEnum.Renderbuffer, format, width, height);
        public void AttachDepth(uint id) => pFramebufferRenderbuffer(GLEnum.Framebuffer, GLEnum.DepthAttachment, GLEnum.Renderbuffer, id);
        public void ClearColor(float red, float green, float blue, float alpha) => pClearColor(red, green, blue, alpha);
        public void CompileShader(uint shader) => pCompileShader(shader);
        public void CompressedTexImage2D(GLEnum target, int level, InternalFormat format, uint width, uint height, int border, uint size, void* data) => pCompressedTexImage2D(target, level, format, width, height, border, size, data);
        public void CompressedTexSubImage2D(GLEnum target, int level, int x, int y, uint width, uint height, InternalFormat format, uint size, void* data) => pCompressedTexSubImage2D(target, level, x, y, width, height, format, size, data);
        public uint CreateProgram() => pCreateProgram();
        public uint CreateShader(ShaderType type) => pCreateShader(type);
        public void DeleteProgram(uint value) => pDeleteProgram(value);
        public void DeleteShader(uint value) => pDeleteShader(value);
        public void UseProgram(uint value) => pUseProgram(value);
        public void LinkProgram(uint value) => pLinkProgram(value);
        public void Disable(EnableCap capability) => pDisable(capability);
        public void Enable(EnableCap capability) => pEnable(capability);
        public void DrawArrays(PrimitiveType primitive, int first, uint count) => pDrawArrays(primitive, first, count);
        public void DrawElements(PrimitiveType primitive, uint count, DrawElementsType type, void* indices) => pDrawElements(primitive, count, type, indices);
        public void EnableVertexAttribArray(uint index) => pEnableVertexAttribArray(index);
        public void DisableVertexAttribArray(uint index) => pDisableVertexAttribArray(index);
        public void FramebufferTexture2D(GLEnum target, GLEnum attachment, GLEnum textureTarget, uint texture, int level) => pFramebufferTexture2D(target, attachment, textureTarget, texture, level);
        public GLEnum GetError() => pGetError();
        public void PixelStore(PixelStoreParameter parameter, int value) => pPixelStorei(parameter, value);
        public void ReadPixels(int x, int y, uint width, uint height, PixelFormat format, PixelType type, void* data) => pReadPixels(x, y, width, height, format, type, data);
        public void Scissor(int x, int y, uint width, uint height) => pScissor(x, y, width, height);
        public void Viewport(int x, int y, uint width, uint height) => pViewport(x, y, width, height);
        public void TexImage2D(GLEnum target, int level, InternalFormat internalFormat, uint width, uint height, int border, PixelFormat format, PixelType type, void* data) => pTexImage2D(target, level, internalFormat, width, height, border, format, type, data);
        public void TexSubImage2D(GLEnum target, int level, int x, int y, uint width, uint height, PixelFormat format, PixelType type, void* data) => pTexSubImage2D(target, level, x, y, width, height, format, type, data);
        public void TexParameter(GLEnum target, GLEnum parameter, int value) => pTexParameteri(target, parameter, value);
        public void Uniform1(int location, int value) => pUniform1i(location, value);
        public void Uniform1(int location, float value) => pUniform1f(location, value);
        public void Uniform2(int location, float x, float y) => pUniform2f(location, x, y);
        public void Uniform3(int location, float x, float y, float z) => pUniform3f(location, x, y, z);
        public void Uniform4(int location, float x, float y, float z, float w) => pUniform4f(location, x, y, z, w);
        public void BindBufferBase(GLEnum target, uint index, uint buffer) => pBindBufferBase(target, index, buffer);
        public void UniformBlockBinding(uint program, uint block, uint binding) => pUniformBlockBinding(program, block, binding);
        public void BindVertexArray(uint array) => pBindVertexArray(array);
        public void DrawElementsBaseVertex(PrimitiveType primitive, uint count, DrawElementsType type, void* indices, int baseVertex) => pDrawElementsBaseVertex(primitive, count, type, indices, baseVertex);
        private void GenBuffersNative(int count, uint* values) => pGenBuffers(count, values);
        private void DeleteBuffersNative(int count, uint* values) => pDeleteBuffers(count, values);
        private void GenTexturesNative(int count, uint* values) => pGenTextures(count, values);
        private void DeleteTexturesNative(int count, uint* values) => pDeleteTextures(count, values);
        private void GenFramebuffersNative(int count, uint* values) => pGenFramebuffers(count, values);
        private void DeleteFramebuffersNative(int count, uint* values) => pDeleteFramebuffers(count, values);
        private void GenVertexArraysNative(int count, uint* values) => pGenVertexArrays(count, values);
        private void DeleteVertexArraysNative(int count, uint* values) => pDeleteVertexArrays(count, values);
        private void GetIntegerNative(GLEnum name, int* value) => pGetIntegerv(name, value);
        private void GetProgramNative(uint program, ProgramPropertyARB name, int* value) => pGetProgramiv(program, name, value);
        private void GetShaderNative(uint shader, ShaderParameterName name, int* value) => pGetShaderiv(shader, name, value);
        private byte* GetStringNative(StringName name) => pGetString(name);
        private byte* GetStringIndexedNative(StringName name, uint index) => pGetStringi(name, index);
        private int GetUniformLocationNative(uint program, byte* name) => pGetUniformLocation(program, name);
        private void BindAttribLocationNative(uint program, uint index, byte* name) => pBindAttribLocation(program, index, name);
        private void ShaderSourceNative(uint shader, int count, byte** source, int* length) => pShaderSource(shader, count, source, length);
        private void GetProgramInfoLogNative(uint value, int capacity, int* length, byte* log) => pGetProgramInfoLog(value, capacity, length, log);
        private void GetShaderInfoLogNative(uint value, int capacity, int* length, byte* log) => pGetShaderInfoLog(value, capacity, length, log);
        private void VertexAttribPointerNative(uint index, int size, VertexAttribPointerType type, byte normalized, uint stride, void* pointer) => pVertexAttribPointer(index, size, type, normalized, stride, pointer);
        private void UniformMatrix4Native(int location, uint count, byte transpose, float* value) => pUniformMatrix4fv(location, count, transpose, value);
        public uint GenBuffer()
        {
            uint value = 0;
            GenBuffersNative(1, &value);
            return value;
        }

        public void DeleteBuffer(uint value) => DeleteBuffersNative(1, &value);
        public uint GenTexture()
        {
            uint value = 0;
            GenTexturesNative(1, &value);
            return value;
        }

        public void DeleteTexture(uint value) => DeleteTexturesNative(1, &value);
        public uint GenFramebuffer()
        {
            uint value = 0;
            GenFramebuffersNative(1, &value);
            return value;
        }

        public void DeleteFramebuffer(uint value) => DeleteFramebuffersNative(1, &value);
        public uint GenVertexArray()
        {
            uint value = 0;
            GenVertexArraysNative(1, &value);
            return value;
        }

        public void DeleteVertexArray(uint value) => DeleteVertexArraysNative(1, &value);
        public int GetInteger(GLEnum name)
        {
            int value = 0;
            GetIntegerNative(name, &value);
            return value;
        }

        public void GetInteger(GLEnum name, out int value) => value = GetInteger(name);
        public int GetProgram(uint program, ProgramPropertyARB name)
        {
            int value = 0;
            GetProgramNative(program, name, &value);
            return value;
        }

        public int GetShader(uint shader, ShaderParameterName name)
        {
            int value = 0;
            GetShaderNative(shader, name, &value);
            return value;
        }

        public string GetStringS(StringName name) => Marshal.PtrToStringUTF8((nint)GetStringNative(name)) ?? string.Empty;
        public bool IsExtensionPresent(string extension)
        {
            if (extensions == null)
            {
                extensions = new HashSet<string>(StringComparer.Ordinal);
                if (pGetStringi == null)
                {
                    extensions.UnionWith(GetStringS(StringName.Extensions).Split(' ', StringSplitOptions.RemoveEmptyEntries));
                }
                else
                {
                    int count = GetInteger(GLEnum.NumExtensions);
                    for (uint i = 0; i < count; i++)
                    {
                        extensions.Add(Marshal.PtrToStringUTF8((nint)GetStringIndexedNative(StringName.Extensions, i)) ?? string.Empty);
                    }
                }
            }

            return extensions.Contains(extension);
        }

        public int GetUniformLocation(uint program, string name)
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(name + '\0');
            fixed (byte* pointer = utf8)
            {
                return GetUniformLocationNative(program, pointer);
            }
        }

        public void BindAttribLocation(uint program, uint index, string name)
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(name + '\0');
            fixed (byte* pointer = utf8)
            {
                BindAttribLocationNative(program, index, pointer);
            }
        }

        public void ShaderSource(uint shader, string source)
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(source);
            int length = utf8.Length;
            fixed (byte* pointer = utf8)
            {
                byte* text = pointer;
                ShaderSourceNative(shader, 1, &text, &length);
            }
        }

        public string GetProgramInfoLog(uint program) => GetInfoLog(program, true);
        public string GetShaderInfoLog(uint shader) => GetInfoLog(shader, false);
        private string GetInfoLog(uint value, bool program)
        {
            int capacity = program ? GetProgram(value, ProgramPropertyARB.InfoLogLength) : GetShader(value, ShaderParameterName.InfoLogLength);
            if (capacity <= 1)
            {
                return string.Empty;
            }

            byte[] bytes = new byte[capacity];
            int length = 0;
            fixed (byte* pointer = bytes)
            {
                if (program)
                {
                    GetProgramInfoLogNative(value, capacity, &length, pointer);
                }
                else
                {
                    GetShaderInfoLogNative(value, capacity, &length, pointer);
                }
            }

            return Encoding.UTF8.GetString(bytes, 0, Math.Clamp(length, 0, capacity));
        }

        public void VertexAttribPointer(uint index, int size, VertexAttribPointerType type, bool normalized, uint stride, void* pointer) => VertexAttribPointerNative(index, size, type, normalized ? (byte)1 : (byte)0, stride, pointer);
        public void UniformMatrix4(int location, uint count, bool transpose, float* value) => UniformMatrix4Native(location, count, transpose ? (byte)1 : (byte)0, value);
    }
}
