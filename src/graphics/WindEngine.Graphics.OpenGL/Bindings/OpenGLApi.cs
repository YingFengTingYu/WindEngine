using System.Runtime.InteropServices;
using System.Text;

namespace WindEngine.Graphics.OpenGL.Bindings
{
    /// <summary>
    /// WindEngine 使用的 GL/GLES 入口。上下文和原生库始终由宿主管理。
    /// .NET 8+ 使用平台默认 ABI；旧目标在绑定时选择 Windows stdcall 或其他系统 cdecl。
    /// 不抑制 GC transition：驱动调用可能等待 GPU 或执行阻塞工作。
    /// </summary>
    public sealed unsafe partial class OpenGLApi : IDisposable
    {
        private readonly Func<string, nint> getProcAddress;
        private HashSet<string> extensions;
        private readonly GlProc01 pAttachShader;
        private readonly GlProc02 pBindBuffer;
        private readonly GlProc02 pBindFramebuffer;
        private readonly GlProc02 pBindTexture;
        private readonly GlProc03 pBlendFuncSeparate;
        private readonly GlProc04 pBufferData;
        private readonly GlProc05 pBufferSubData;
        private readonly GlProc06 pCheckFramebufferStatus;
        private readonly GlProc07 pClear;
        private readonly GlProc08 pClearColor;
        private readonly GlProc09 pCompileShader;
        private readonly GlProc10 pCompressedTexImage2D;
        private readonly GlProc11 pCompressedTexSubImage2D;
        private readonly GlProc12 pCreateProgram;
        private readonly GlProc13 pCreateShader;
        private readonly GlProc09 pDeleteProgram;
        private readonly GlProc09 pDeleteShader;
        private readonly GlProc09 pUseProgram;
        private readonly GlProc09 pLinkProgram;
        private readonly GlProc14 pDisable;
        private readonly GlProc14 pEnable;
        private readonly GlProc15 pDrawArrays;
        private readonly GlProc16 pDrawElements;
        private readonly GlProc09 pEnableVertexAttribArray;
        private readonly GlProc09 pDisableVertexAttribArray;
        private readonly GlProc17 pFramebufferTexture2D;
        private readonly GlProc18 pGetError;
        private readonly GlProc19 pPixelStorei;
        private readonly GlProc20 pReadPixels;
        private readonly GlProc21 pScissor;
        private readonly GlProc21 pViewport;
        private readonly GlProc22 pTexImage2D;
        private readonly GlProc23 pTexSubImage2D;
        private readonly GlProc24 pTexParameteri;
        private readonly GlProc25 pUniform1i;
        private readonly GlProc26 pUniform1f;
        private readonly GlProc27 pUniform2f;
        private readonly GlProc28 pUniform3f;
        private readonly GlProc29 pUniform4f;
        private GlProc30 pBindBufferBase;
        private GlProc31 pUniformBlockBinding;
        private GlProc09 pBindVertexArray;
        private GlProc32 pDrawElementsBaseVertex;
        private readonly GlProc33 pGenBuffers;
        private readonly GlProc33 pDeleteBuffers;
        private readonly GlProc33 pGenTextures;
        private readonly GlProc33 pDeleteTextures;
        private readonly GlProc33 pGenFramebuffers;
        private readonly GlProc33 pDeleteFramebuffers;
        private GlProc33 pGenVertexArrays;
        private GlProc33 pDeleteVertexArrays;
        private readonly GlProc34 pGetIntegerv;
        private readonly GlProc35 pGetProgramiv;
        private readonly GlProc36 pGetShaderiv;
        private readonly GlProc37 pGetString;
        private GlProc38 pGetStringi;
        private readonly GlProc39 pGetUniformLocation;
        private readonly GlProc40 pBindAttribLocation;
        private readonly GlProc41 pShaderSource;
        private readonly GlProc42 pGetProgramInfoLog;
        private readonly GlProc42 pGetShaderInfoLog;
        private readonly GlProc43 pVertexAttribPointer;
        private readonly GlProc44 pUniformMatrix4fv;
        private readonly GlProc45 pDepthMask;
        private GlProc46 pClearDepth;
        private GlProc47 pClearDepthf;
        private readonly GlProc33 pGenRenderbuffers;
        private readonly GlProc33 pDeleteRenderbuffers;
        private readonly GlProc02 pBindRenderbuffer;
        private readonly GlProc48 pRenderbufferStorage;
        private readonly GlProc49 pFramebufferRenderbuffer;
        private GlProc50 renderbufferStorageMultisample;
        private GlProc51 getRenderbufferParameter;
        private GlProc52 blitFramebuffer;
        private OpenGLApi(Func<string, nint> getProcAddress, bool forceFixedFunction = false)
        {
            this.getProcAddress = getProcAddress ?? throw new ArgumentNullException(nameof(getProcAddress));
            pBindTexture = BindGlProc02(Resolve("glBindTexture"));
            pClear = BindGlProc07(Resolve("glClear"));
            pClearColor = BindGlProc08(Resolve("glClearColor"));
            pDisable = BindGlProc14(Resolve("glDisable"));
            pEnable = BindGlProc14(Resolve("glEnable"));
            pDrawArrays = BindGlProc15(Resolve("glDrawArrays"));
            pGetError = BindGlProc18(Resolve("glGetError"));
            pPixelStorei = BindGlProc19(Resolve("glPixelStorei"));
            pReadPixels = BindGlProc20(Resolve("glReadPixels"));
            pScissor = BindGlProc21(Resolve("glScissor"));
            pViewport = BindGlProc21(Resolve("glViewport"));
            pTexImage2D = BindGlProc22(Resolve("glTexImage2D"));
            pTexSubImage2D = BindGlProc23(Resolve("glTexSubImage2D"));
            pTexParameteri = BindGlProc24(Resolve("glTexParameteri"));
            pGenTextures = BindGlProc33(Resolve("glGenTextures"));
            pDeleteTextures = BindGlProc33(Resolve("glDeleteTextures"));
            pGetIntegerv = BindGlProc34(Resolve("glGetIntegerv"));
            pGetString = BindGlProc37(Resolve("glGetString"));

            // Resolve only GL 1.1 / ES 1.0 common functions until the current context is known.
            var version = GetStringS(StringName.Version);
            bool embedded = version.StartsWith("OpenGL ES", StringComparison.Ordinal);
            var match = System.Text.RegularExpressions.Regex.Match(version, @"(\d+)\.(\d+)");
            if (!match.Success) throw new NotSupportedException("OpenGL requires a current context with a version string.");
            ContextVersion = uint.Parse(match.Groups[1].Value) * 100 + uint.Parse(match.Groups[2].Value) * 10;
            if (version.StartsWith("OpenGL ES-CL", StringComparison.Ordinal) || !embedded && ContextVersion < 110)
                throw new NotSupportedException("Fixed-function drawing requires OpenGL 1.1 or OpenGL ES Common (float arrays).");
            FixedFunction = forceFixedFunction || ContextVersion < (embedded ? 200u : 320u);
            if (FixedFunction)
            {
                LoadClientArrays();
                // Desktop GL before 1.3 may only export the ARB entry point.
                if (embedded || ContextVersion >= 130)
                {
                    try { pCompressedTexImage2D = BindGlProc10(Resolve("glCompressedTexImage2D")); }
                    catch (Exception ex) when (OptionalEntryMissing(ex)) { }
                }
                if (!embedded && !HasCompressedUpload && IsExtensionPresent("GL_ARB_texture_compression"))
                {
                    try { pCompressedTexImage2D = BindGlProc10(Resolve("glCompressedTexImage2DARB")); }
                    catch (Exception ex) when (OptionalEntryMissing(ex)) { }
                }
                if (ContextVersion >= (embedded ? 110u : 150u))
                {
                    try
                    {
                        pBindBuffer = BindGlProc02(Resolve("glBindBuffer"));
                        pBufferData = BindGlProc04(Resolve("glBufferData"));
                        pDeleteBuffers = BindGlProc33(Resolve("glDeleteBuffers"));
                        pGenBuffers = BindGlProc33(Resolve("glGenBuffers"));
                        HasFixedBuffers = true;
                    }
                    catch (Exception ex) when (OptionalEntryMissing(ex)) { }
                }

                string suffix = embedded ? IsExtensionPresent("GL_OES_framebuffer_object") ? "OES" : null :
                    ContextVersion >= 300 || IsExtensionPresent("GL_ARB_framebuffer_object") ? "" :
                    IsExtensionPresent("GL_EXT_framebuffer_object") ? "EXT" : null;
                if (suffix != null)
                {
                    try
                    {
                        pBindFramebuffer = BindGlProc02(Resolve("glBindFramebuffer" + suffix));
                        pCheckFramebufferStatus = BindGlProc06(Resolve("glCheckFramebufferStatus" + suffix));
                        pFramebufferTexture2D = BindGlProc17(Resolve("glFramebufferTexture2D" + suffix));
                        pGenFramebuffers = BindGlProc33(Resolve("glGenFramebuffers" + suffix));
                        pDeleteFramebuffers = BindGlProc33(Resolve("glDeleteFramebuffers" + suffix));
                        HasFramebuffers = true;
                    }
                    catch (Exception ex) when (OptionalEntryMissing(ex)) { }
                }
                return;
            }

            HasFramebuffers = true;
            pAttachShader = BindGlProc01(Resolve("glAttachShader"));
            pBindBuffer = BindGlProc02(Resolve("glBindBuffer"));
            pBindFramebuffer = BindGlProc02(Resolve("glBindFramebuffer"));
            pDepthMask = BindGlProc45(Resolve("glDepthMask"));
            pBlendFuncSeparate = BindGlProc03(Resolve("glBlendFuncSeparate"));
            pBufferData = BindGlProc04(Resolve("glBufferData"));
            pBufferSubData = BindGlProc05(Resolve("glBufferSubData"));
            pCheckFramebufferStatus = BindGlProc06(Resolve("glCheckFramebufferStatus"));
            pGenRenderbuffers = BindGlProc33(Resolve("glGenRenderbuffers"));
            pDeleteRenderbuffers = BindGlProc33(Resolve("glDeleteRenderbuffers"));
            pBindRenderbuffer = BindGlProc02(Resolve("glBindRenderbuffer"));
            pRenderbufferStorage = BindGlProc48(Resolve("glRenderbufferStorage"));
            pFramebufferRenderbuffer = BindGlProc49(Resolve("glFramebufferRenderbuffer"));
            pCompileShader = BindGlProc09(Resolve("glCompileShader"));
            pCompressedTexImage2D = BindGlProc10(Resolve("glCompressedTexImage2D"));
            pCompressedTexSubImage2D = BindGlProc11(Resolve("glCompressedTexSubImage2D"));
            pCreateProgram = BindGlProc12(Resolve("glCreateProgram"));
            pCreateShader = BindGlProc13(Resolve("glCreateShader"));
            pDeleteProgram = BindGlProc09(Resolve("glDeleteProgram"));
            pDeleteShader = BindGlProc09(Resolve("glDeleteShader"));
            pUseProgram = BindGlProc09(Resolve("glUseProgram"));
            pLinkProgram = BindGlProc09(Resolve("glLinkProgram"));
            pDrawElements = BindGlProc16(Resolve("glDrawElements"));
            pEnableVertexAttribArray = BindGlProc09(Resolve("glEnableVertexAttribArray"));
            pDisableVertexAttribArray = BindGlProc09(Resolve("glDisableVertexAttribArray"));
            pFramebufferTexture2D = BindGlProc17(Resolve("glFramebufferTexture2D"));
            pUniform1i = BindGlProc25(Resolve("glUniform1i"));
            pUniform1f = BindGlProc26(Resolve("glUniform1f"));
            pUniform2f = BindGlProc27(Resolve("glUniform2f"));
            pUniform3f = BindGlProc28(Resolve("glUniform3f"));
            pUniform4f = BindGlProc29(Resolve("glUniform4f"));
            pGenBuffers = BindGlProc33(Resolve("glGenBuffers"));
            pDeleteBuffers = BindGlProc33(Resolve("glDeleteBuffers"));
            pGenFramebuffers = BindGlProc33(Resolve("glGenFramebuffers"));
            pDeleteFramebuffers = BindGlProc33(Resolve("glDeleteFramebuffers"));
            pGetProgramiv = BindGlProc35(Resolve("glGetProgramiv"));
            pGetShaderiv = BindGlProc36(Resolve("glGetShaderiv"));
            pGetUniformLocation = BindGlProc39(Resolve("glGetUniformLocation"));
            pBindAttribLocation = BindGlProc40(Resolve("glBindAttribLocation"));
            pShaderSource = BindGlProc41(Resolve("glShaderSource"));
            pGetProgramInfoLog = BindGlProc42(Resolve("glGetProgramInfoLog"));
            pGetShaderInfoLog = BindGlProc42(Resolve("glGetShaderInfoLog"));
            pVertexAttribPointer = BindGlProc43(Resolve("glVertexAttribPointer"));
            pUniformMatrix4fv = BindGlProc44(Resolve("glUniformMatrix4fv"));
        }

        public static OpenGLApi GetApi(Func<string, nint> getProcAddress)
        {
            return new OpenGLApi(getProcAddress);
        }

        internal void InitializeProfile(bool openGLES, uint apiVersion)
        {
            if (openGLES)
                pClearDepthf = BindGlProc47(Resolve("glClearDepthf"));
            else
                pClearDepth = BindGlProc46(Resolve("glClearDepth"));

            // ES2 宿主可能在查询不存在的入口时抛异常，不能预先加载 ES3 / 桌面专用入口。
            if (apiVersion >= 300)
            {
                pBindBufferBase = BindGlProc30(Resolve("glBindBufferBase"));
                pUniformBlockBinding = BindGlProc31(Resolve("glUniformBlockBinding"));
                pGetStringi = BindGlProc38(Resolve("glGetStringi"));
            }

            if (!openGLES)
            {
                pBindVertexArray = BindGlProc09(Resolve("glBindVertexArray"));
                pDrawElementsBaseVertex = BindGlProc32(Resolve("glDrawElementsBaseVertex"));
                pGenVertexArrays = BindGlProc33(Resolve("glGenVertexArrays"));
                pDeleteVertexArrays = BindGlProc33(Resolve("glDeleteVertexArrays"));
            }
        }

        private GlProc53 drawIndexedInstances;

        internal bool LoadMultisampleFunctions(string suffix)
        {
            if (blitFramebuffer != null) return true;
            try
            {
                renderbufferStorageMultisample = BindGlProc50(Resolve("glRenderbufferStorageMultisample" + suffix));
                getRenderbufferParameter = BindGlProc51(Resolve("glGetRenderbufferParameteriv"));
                blitFramebuffer = BindGlProc52(Resolve("glBlitFramebuffer" + suffix));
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
            if (drawIndexedInstances == null) drawIndexedInstances = BindGlProc53(Resolve("glDrawElementsInstanced"));
            drawIndexedInstances(primitive, count, type, null, instances);
        }
        private GlProc09 activeTexture;
        private GlProc33 drawBuffers;
        internal void ActiveTexture(int unit)
        {
            if (activeTexture == null) activeTexture = BindGlProc09(Resolve("glActiveTexture"));
            activeTexture(0x84c0u + (uint)unit);
        }
        internal void DrawBuffers(ReadOnlySpan<uint> attachments, bool extension)
        {
            if (drawBuffers == null) drawBuffers = BindGlProc33(Resolve(extension ? "glDrawBuffersEXT" : "glDrawBuffers"));
            fixed (uint* data = &BclCompat.PinReadOnly(attachments)) drawBuffers(attachments.Length, data);
        }

        private nint Resolve(string name)
        {
            nint address = getProcAddress(name);
            if (address == 0 || address == 1 || address == 2 || address == 3 || address == -1)
            {
                throw new EntryPointNotFoundException($"OpenGL entry point '{name}' is unavailable.");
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
        public void BlendFuncSeparate(GLEnum sourceRgb, GLEnum destinationRgb, GLEnum sourceAlpha, GLEnum destinationAlpha)
        {
            if (FixedFunction) fixedBlend(sourceRgb, destinationRgb);
            else pBlendFuncSeparate(sourceRgb, destinationRgb, sourceAlpha, destinationAlpha);
        }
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
        internal bool HasCompressedUpload => pCompressedTexImage2D != null;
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

        internal int GetFreeTextureMemoryAti()
        {
            // GL_ATI_meminfo writes all four values. The auxiliary pool can overlap system RAM.
            int* values = stackalloc int[4];
            values[0] = 0;
            GetIntegerNative((GLEnum)0x87FC, values);
            return values[0];
        }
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

        private static string ReadGlString(nint address)
        {
#if WINDENGINE_WINDOWS_LEGACY
            // GL version and extension names are ASCII.
            return Marshal.PtrToStringAnsi(address) ?? string.Empty;
#else
            return Marshal.PtrToStringUTF8(address) ?? string.Empty;
#endif
        }

        public string GetStringS(StringName name) => ReadGlString((nint)GetStringNative(name));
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
                        extensions.Add(ReadGlString((nint)GetStringIndexedNative(StringName.Extensions, i)));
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
