using WindEngine.OpenGLBindings;
using GL = WindEngine.OpenGLBindings.OpenGLApi;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Runtime.CompilerServices;
using GlPixelFormat = WindEngine.OpenGLBindings.PixelFormat;

namespace WindEngine
{
    internal enum OpenGLPrimitiveType
    {
        IndexedQuads,
        Triangles,
        Lines
    }

    [Flags]
    internal enum OpenGLBatchEffects
    {
        None = 0,
        MirrorVertically = 1,
        MirrorHorizontally = 2
    }

    public unsafe partial class OpenGLGraphicsDriver : IGraphicsDriver, Assets.IAssetTextureDriver, IMultisampleRenderTargetDriver
    {
        public RenderContext Context => RenderDevice.Context;

        private const int MaxVertices = 16384;
        private const int MaxQuadIndexVertices = 65532;
        private const uint InvalidStateObject = uint.MaxValue;
        private readonly IGraphicsDriverHost host;
        private readonly GL gl;
        private readonly bool isOpenGLES;
        private int appliedVertexLayoutBase = -1;
        private HashSet<string> es2Extensions;
        private GLVertex[] vertices = new GLVertex[MaxVertices];
        private PendingDrawCommand[] pendingDrawCommands = new PendingDrawCommand[1024];
        private RenderEffectParameterSnapshot[] renderEffectParameterSnapshots = new RenderEffectParameterSnapshot[16];
        private readonly Dictionary<RenderEffectPass, uint> renderEffectPrograms = new();
        private readonly Dictionary<uint, RenderEffectUniform[]> renderEffectUniforms = new();
        private uint program;
        private uint vertexArray;
        private uint vertexBuffer;
        private uint quadIndexBuffer;
        private uint renderEffectConstantBuffer;
        private readonly RenderConstantCache effectBufferCache = new();
        private readonly RenderConstantCache[] tintUniformCaches = [new(), new(), new(), new()];
        private uint appliedProgram = InvalidStateObject;
        private uint appliedArrayBuffer = InvalidStateObject;
        private uint appliedElementArrayBuffer = InvalidStateObject;
        private uint appliedTexture2D = InvalidStateObject;
        private uint appliedFramebuffer = InvalidStateObject;
        private int useTextureLocation;
        private int textureLocation;
        private int appliedUseTexture = -1;
        private int appliedDrawMode = -1;
        private int appliedViewportWidth = -1;
        private int appliedViewportHeight = -1;
        private int appliedViewportY = -1;
        private int screenFramebufferOffsetY;
        private int vertexCount;
        private int batchStartVertex;
        private int pendingDrawCommandCount;
        private int renderEffectParameterSnapshotCount;
        private int vertexBufferOffset;
        private int vertexBufferCapacity = MaxVertices;
        private int quadIndexVertexCapacity;
        private bool vertexBufferNeedsOrphan;
        private OpenGLTexture currentTexture;
        private OpenGLPrimitiveType currentPrimitiveType = OpenGLPrimitiveType.Triangles;
        private int currentDrawMode;
        private bool currentAdditive;
        private bool currentScissorEnabled;
        private Rect currentScissorRect;
        private bool? appliedScissorEnabled;
        private Rect appliedScissorRect;
        private int appliedScissorTargetHeight = -1;
        private float currentOffsetX;
        private float currentOffsetY;
        private float vertexProjectionScaleX;
        private float vertexProjectionScaleY;
        private float vertexProjectionOffsetX;
        private float vertexProjectionOffsetY;
        private Transform2D? currentTransform;
        private ulong currentTransformStackVersion;
        private bool cachedBatchClipValid;
        private Rect cachedBatchClipSource;
        private Rect cachedBatchDeviceClip;
        private Image cachedBatchClipTarget;
        private HRenderContext currentContext = HRenderContext.Screen;
        private RenderEffectPass activeRenderEffectPass;
        private RenderEffectParameterSnapshot activeRenderEffectParameters;
        private HRenderContext activeRenderEffectContext;
        private uint activeRenderEffectProgram;
        private OpenGLDeviceImage whitePixel;
        private bool disposed;
        public OpenGLGraphicsDriver(IGraphicsDriverHost host, GL gl) : this(host, gl, false)
        {
        }

        protected OpenGLGraphicsDriver(IGraphicsDriverHost host, GL gl, bool isOpenGLES)
        {
            this.isOpenGLES = isOpenGLES;
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            this.gl = gl ?? throw new ArgumentNullException(nameof(gl));
            MaxAssetTextureWidth = gl.GetInteger(GLEnum.MaxTextureSize);
            int vertexUniformVectors = isOpenGLES ? gl.GetInteger(GLEnum.MaxVertexUniformVectors)
                : gl.GetInteger(GLEnum.MaxVertexUniformComponents) / 4;
            // Reserve four vectors for the camera transform, then four per joint matrix.
            MaxSkinJoints = Math.Clamp((vertexUniformVectors - 4) / 4, 0, 128);
            if (!isOpenGLES)
            {
                ValidateDeviceCapabilities();
            }

            RenderEffectApiVersion = isOpenGLES ? DetectRenderEffectApiVersion() : 330;
            if (RenderEffectApiVersion >= 300 || IsExtensionPresent("GL_EXT_draw_buffers"))
                MaxColorTargets = Math.Clamp(Math.Min(gl.GetInteger((GLEnum)0x8824), gl.GetInteger((GLEnum)0x8cdf)), 1, 16);
            gl.InitializeProfile(isOpenGLES, RenderEffectApiVersion);
            RenderDevice = new OpenGLRenderDevice(this);
            InitializeDeviceObjects();
            uint computeVersion = isOpenGLES ? RenderEffectApiVersion :
                (uint)(gl.GetInteger(GLEnum.MajorVersion) * 100 + gl.GetInteger(GLEnum.MinorVersion) * 10);
            if (computeVersion >= (isOpenGLES ? 310u : 430u) && gl.TryInitializeCompute())
                this.computeDevice = new GLComputeDevice(this, computeVersion);
        }

        public RenderDevice RenderDevice { get; }
        public object NativeSpriteBatch => null;
        public object NativeGraphicsDevice => this.gl;
        public int BackBufferWidth => this.host.BackBufferWidth;
        public int BackBufferHeight => this.host.BackBufferHeight;
        public int DisplayWidth => this.host.DisplayWidth;
        public int DisplayHeight => this.host.DisplayHeight;
        public bool CanToggleFullScreen => this.host.CanToggleFullScreen;
        public bool IsFullScreen => this.host.IsFullScreen;
        public int PreferredBackBufferWidth { get; private set; } = 800;
        public int PreferredBackBufferHeight { get; private set; } = 600;
        public int ViewportWidth => GetCurrentTargetWidth();
        public int ViewportHeight => GetCurrentTargetHeight();
        public bool SupportsRenderEffects => true;
        public uint RenderEffectApiVersion { get; }
        internal string RenderEffectBackend => this.isOpenGLES ? "opengles" : "opengl";
        public uint DefaultFramebuffer { get; set; }
        private bool IsScreenTarget => this.currentContext.IsScreen;

        public void Present()
        {
            SubmitPendingDraws();
            this.vertexBufferNeedsOrphan = true;
        }

        internal void InvokeOnRenderThread(Action action)
        {
            this.host.InvokeOnRenderThread(action);
        }

        internal T InvokeOnRenderThread<T>(Func<T> action)
        {
            return this.host.InvokeOnRenderThread(action);
        }

        public void OnDrawableSizeChanged(int framebufferOffsetY = 0)
        {
            if (this.isOpenGLES && !IsScreenTarget)
            {
                return;
            }

            SubmitPendingDraws();
            // 部分宿主的屏幕 drawable 包含底部不可见的兼容区域。
            // GL 原点在左下角，仅屏幕目标需要此偏移，离屏纹理仍从零开始。
            this.screenFramebufferOffsetY = this.isOpenGLES ? 0 : Math.Max(0, framebufferOffsetY);
            if (IsScreenTarget)
            {
                SetViewport(BackBufferWidth, BackBufferHeight);
                UpdateVertexProjection();
            }
        }

        private uint AssetInternalFormat(string encoding) => encoding switch
        {
            "rgba8888" => 0x1908,
            "rgba4444" => isOpenGLES && RenderEffectApiVersion < 300 ? 0x1908u : 0x8056u,
            "rgba5551" => isOpenGLES && RenderEffectApiVersion < 300 ? 0x1908u : 0x8057u,
            "rgb565" => isOpenGLES && RenderEffectApiVersion >= 300 ? 0x8D62u : 0x1907u,
            "bc1" when IsExtensionPresent("GL_EXT_texture_compression_s3tc") => 0x83F1,
            "bc2" when IsExtensionPresent("GL_EXT_texture_compression_s3tc") => 0x83F2,
            "bc3" when IsExtensionPresent("GL_EXT_texture_compression_s3tc") => 0x83F3,
            "bc4" when !isOpenGLES && RenderEffectApiVersion >= 300 || IsExtensionPresent("GL_ARB_texture_compression_rgtc") || IsExtensionPresent("GL_EXT_texture_compression_rgtc") => 0x8DBB,
            "bc5" when !isOpenGLES && RenderEffectApiVersion >= 300 || IsExtensionPresent("GL_ARB_texture_compression_rgtc") || IsExtensionPresent("GL_EXT_texture_compression_rgtc") => 0x8DBD,
            "fxt1-rgb" when IsExtensionPresent("GL_3DFX_texture_compression_FXT1") => 0x86B0,
            "bc6h-ufloat" when IsExtensionPresent("GL_ARB_texture_compression_bptc") || IsExtensionPresent("GL_EXT_texture_compression_bptc") => 0x8E8F,
            "bc6h-sfloat" when IsExtensionPresent("GL_ARB_texture_compression_bptc") || IsExtensionPresent("GL_EXT_texture_compression_bptc") => 0x8E8E,
            "bc7" when IsExtensionPresent("GL_ARB_texture_compression_bptc") || IsExtensionPresent("GL_EXT_texture_compression_bptc") => 0x8E8C,
            "etc1" when IsExtensionPresent("GL_OES_compressed_ETC1_RGB8_texture") => 0x8D64,
            "etc1" when isOpenGLES && RenderEffectApiVersion >= 300 => 0x9274,
            "etc2-rgb" when isOpenGLES && RenderEffectApiVersion >= 300 || IsExtensionPresent("GL_ARB_ES3_compatibility") => 0x9274,
            "etc2-rgba1" when isOpenGLES && RenderEffectApiVersion >= 300 || IsExtensionPresent("GL_ARB_ES3_compatibility") => 0x9276,
            "etc2-rgba" when isOpenGLES && RenderEffectApiVersion >= 300 || IsExtensionPresent("GL_ARB_ES3_compatibility") => 0x9278,
            "eac-r11" when isOpenGLES && RenderEffectApiVersion >= 300 || IsExtensionPresent("GL_ARB_ES3_compatibility") => 0x9270,
            "eac-rg11" when isOpenGLES && RenderEffectApiVersion >= 300 || IsExtensionPresent("GL_ARB_ES3_compatibility") => 0x9272,
            "pvrtc1-4" when IsExtensionPresent("GL_IMG_texture_compression_pvrtc") => 0x8C02,
            "pvrtc1-2-rgba" when IsExtensionPresent("GL_IMG_texture_compression_pvrtc") => 0x8C03,
            "pvrtc1-4-rgb" when IsExtensionPresent("GL_IMG_texture_compression_pvrtc") => 0x8C00,
            "pvrtc1-2-rgb" when IsExtensionPresent("GL_IMG_texture_compression_pvrtc") => 0x8C01,
            "pvrtc2-2" when IsExtensionPresent("GL_IMG_texture_compression_pvrtc2") => 0x9137,
            "pvrtc2-4" or "pvrtc2-4-rgb" when IsExtensionPresent("GL_IMG_texture_compression_pvrtc2") => 0x9138,
            "atc-rgb" when IsExtensionPresent("GL_AMD_compressed_ATC_texture") => 0x8C92,
            "atc-rgba-explicit" when IsExtensionPresent("GL_AMD_compressed_ATC_texture") => 0x8C93,
            "atc-rgba-interpolated" when IsExtensionPresent("GL_AMD_compressed_ATC_texture") => 0x87EE,
            _ when Assets.AssetTextureCodec.TryAstc(encoding, out int index, out bool hdr) &&
                (IsExtensionPresent("GL_KHR_texture_compression_astc_hdr") ||
                 !hdr && (isOpenGLES && RenderEffectApiVersion >= 320 || IsExtensionPresent("GL_KHR_texture_compression_astc_ldr"))) => (uint)(0x93B0 + index),
            _ => 0
        };

        public bool ConsumesUploadBeforeReturn => true;

        public int MaxAssetTextureWidth { get; private set; }
        public int MaxAssetTextureHeight => MaxAssetTextureWidth;

        public bool SupportsAssetTexture(string encoding,IReadOnlyList<Assets.AssetMip> mips)
        {
            if (!host.IsRenderThread) return InvokeOnRenderThread(() => SupportsAssetTexture(encoding,mips));
            if (AssetInternalFormat(encoding) == 0) return false;
            if (!Assets.AssetTextureCodec.IsPvrtc1(encoding)) return true;
            var first = mips[0];
            return System.Numerics.BitOperations.IsPow2(first.Width) && System.Numerics.BitOperations.IsPow2(first.Height)
                && (!OperatingSystem.IsIOS() || first.Width == first.Height);
        }

        public DeviceImage CreateAssetTexture(string encoding,IReadOnlyList<Assets.AssetMip> mips,ReadOnlyMemory<byte> data)
        {
            if (!host.IsRenderThread) return InvokeOnRenderThread(() => CreateAssetTexture(encoding,mips,data));
            SubmitPendingDraws();
            var first = mips[0];
            var internalFormat = (InternalFormat)AssetInternalFormat(encoding);
            var texture = new OpenGLTexture(this,gl.GenTexture(),0,first.Width,first.Height,false);
            try
            {
                BindTexture2D(texture.TextureId);
                bool limitLevels = !isOpenGLES || RenderEffectApiVersion >= 300;
                bool useMips = mips.Count > 1 && (limitLevels || mips[^1] is { Width:1,Height:1 } &&
                    System.Numerics.BitOperations.IsPow2(first.Width) && System.Numerics.BitOperations.IsPow2(first.Height));
                texture.MinFilter = useMips ? 0x2703 : (int)GLEnum.Linear;
                gl.TexParameter(GLEnum.Texture2D,GLEnum.TextureMinFilter,texture.MinFilter);
                gl.TexParameter(GLEnum.Texture2D,GLEnum.TextureMagFilter,(int)GLEnum.Linear);
                gl.TexParameter(GLEnum.Texture2D,GLEnum.TextureWrapS,(int)GLEnum.ClampToEdge);
                gl.TexParameter(GLEnum.Texture2D,GLEnum.TextureWrapT,(int)GLEnum.ClampToEdge);
                if (limitLevels) gl.TexParameter(GLEnum.Texture2D,(GLEnum)0x813D,mips.Count-1);
                gl.PixelStore(PixelStoreParameter.UnpackAlignment,1);
                for (int i = 0; i < mips.Count; i++)
                {
                    var m = mips[i];
                    fixed (byte* ptr = data.Span.Slice(checked((int)m.Offset),m.Length))
                    {
                        if (encoding is "rgba8888" or "rgba4444" or "rgba5551" or "rgb565")
                            gl.TexImage2D(GLEnum.Texture2D,i,internalFormat,(uint)m.Width,(uint)m.Height,0,
                                (GlPixelFormat)(encoding == "rgb565" ? 0x1907 : 0x1908),
                                (PixelType)(encoding == "rgb565" ? 0x8363 : encoding == "rgba5551" ? 0x8034 : encoding == "rgba4444" ? 0x8033 : 0x1401),ptr);
                        else gl.CompressedTexImage2D(GLEnum.Texture2D,i,internalFormat,(uint)m.Width,(uint)m.Height,0,(uint)m.Length,ptr);
                    }
                    var error = gl.GetError();
                    if ((uint)error != 0) throw new InvalidOperationException($"GL asset upload failed for {encoding} level {i}: {error}.");
                }
                return new OpenGLDeviceImage(this,texture,true,0,0,first.Width,first.Height);
            }
            catch { texture.Dispose(); throw; }
        }

        public DeviceImage CreateImage(int width, int height)
        {
            OpenGLTexture texture = CreateNativeTexture(width, height, false);
            return new OpenGLDeviceImage(this, texture, true, 0, 0, width, height);
        }

        public DeviceImage CreateImage(ReadOnlySpan<ushort> pixels, int width, int height, PixelFormat format)
        {
            byte[] rgba = Assets.AssetTextureUpload.ExpandPackedPixels(pixels, width, height, format);
            OpenGLDeviceImage image = (OpenGLDeviceImage)CreateImage(width, height);
            try
            {
                UploadTextureData(image.Texture, 0, 0, width, height, rgba);
                return image;
            }
            catch { image.Dispose(); throw; }
        }

        public DeviceImage CreateRenderTarget(int width, int height)
        {
            OpenGLTexture texture = CreateNativeTexture(width, height, true);
            return new OpenGLDeviceImage(this, texture, true, 0, 0, width, height);
        }

        public Image CreateImage(Image parent, int s, int t, int width, int height)
        {
            return new Image(parent, s, t, width, height);
        }

        public DeviceImage CreateImageFromNativeTexture(object nativeTexture, int s, int t, int width, int height)
        {
            if (nativeTexture is not OpenGLTexture texture)
            {
                throw new ArgumentException("Expected an OpenGL texture.", nameof(nativeTexture));
            }

            return new OpenGLDeviceImage(this, texture, false, s, t, width, height);
        }

        public DeviceImage CreateImageFromNativeRenderTarget(object nativeRenderTarget)
        {
            if (nativeRenderTarget is not OpenGLTexture texture || !texture.IsRenderTarget)
            {
                throw new ArgumentException("Expected an OpenGL render target texture.", nameof(nativeRenderTarget));
            }

            return new OpenGLDeviceImage(this, texture, false, 0, 0, texture.Width, texture.Height);
        }

        public DeviceImage CreateImageCopy(Image image)
        {
            if (Assets.AssetImage.TryCopy(this, image, out var assetCopy)) return assetCopy;
            OpenGLTexture source = GetTexture(image);
            OpenGLDeviceImage copy = (OpenGLDeviceImage)CreateImage(source.Width, source.Height);
            int[] data = new int[source.Width * source.Height];
            GetImageData(image, data);
            SetImageData(copy, data);
            return copy;
        }

        public void GetImageData(Image image, int[] data)
        {
            if (Assets.AssetImage.Read(this, image, data)) return;
            OpenGLTexture texture = GetTexture(image);
            byte[] rgba = ReadTextureData(texture);
            int pixelCount = Math.Min(data.Length, texture.Width * texture.Height);
            for (int i = 0, src = 0; i < pixelCount; i++, src += 4)
            {
                data[i] = rgba[src] | (rgba[src + 1] << 8) | (rgba[src + 2] << 16) | (rgba[src + 3] << 24);
            }
        }

        public void SetImageData(Image image, int[] data)
        {
            if (Assets.AssetImage.Write(this, image, null, data)) return;
            OpenGLTexture texture = GetTexture(image);
            byte[] rgba = ConvertPackedAbgrToRgba(data, texture.Width, texture.Height);
            UploadTextureData(texture, 0, 0, texture.Width, texture.Height, rgba);
        }

        public void SetImageData(Image image, Rect? destination, Array data)
        {
            if (Assets.AssetImage.Write(this, image, destination, data)) return;
            OpenGLTexture texture = GetTexture(image);
            Rect rect = destination ?? new Rect(0, 0, texture.Width, texture.Height);
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            byte[] rgba = data switch
            {
                int[] ints => ConvertPackedAbgrToRgba(ints, rect.Width, rect.Height),
                ushort[] ushorts => ConvertRgb565ToRgba(ushorts, rect.Width, rect.Height),
                byte[] bytes => ImagePixels.GetRgbaBytes(bytes, rect.Width, rect.Height),
                _ => throw new NotSupportedException($"Unsupported texture data type: {data.GetType().FullName}")
            };
            UploadTextureData(texture, rect.X, rect.Y, rect.Width, rect.Height, rgba);
        }

        public void SetPreferredBackBufferSize(int width, int height)
        {
            PreferredBackBufferWidth = Math.Max(1, width);
            PreferredBackBufferHeight = Math.Max(1, height);
        }

        public void SetFullScreen(bool isFullScreen)
        {
            this.host.SetFullScreen(isFullScreen);
        }

        public void SetHardwareModeSwitch(bool hardwareModeSwitch)
        {
        }

        public void SetSupportedOrientations(RenderDisplayOrientation supportedOrientations)
        {
        }

        public void ApplyScreenChanges()
        {
            if (!IsFullScreen)
            {
                this.host.SetPreferredWindowSize(PreferredBackBufferWidth, PreferredBackBufferHeight);
            }
        }

        public void ToggleFullScreen()
        {
            this.host.ToggleFullScreen();
        }

        public void BeginFrame(int drawMode, RenderSortMode sortMode, RenderRasterizerMode rasterizerMode, Transform2D? transform)
        {
            this.currentAdditive = drawMode == (int)DrawMode.Additive;
            this.currentTransform = transform;
            this.currentTransformStackVersion = Context.TransformStackVersion;
            this.cachedBatchClipValid = false;
            UpdateVertexProjection();
            if (rasterizerMode != RenderRasterizerMode.Scissor)
            {
                SetScissorState(false, default);
            }

            Context.SpriteBatchBegan = true;
        }

        public void EndFrame()
        {
            FlushBatch();
            if (this.multisampleTarget != null)
            {
                SubmitPendingDraws();
                ResolveMultisampleTarget();
                BindCurrentFramebuffer();
            }
            Context.SpriteBatchBegan = false;
            SetScissorState(false, default);
        }

        public void SetupPrimitiveMatrices()
        {
        }

        public void SetupPrimitiveMatrices(int width, int height)
        {
        }

        public void EndDrawImageTransformed(Graphics graphics, bool startSpriteBatch)
        {
            FlushBatch();
            if (!startSpriteBatch || graphics == null)
            {
                return;
            }

            Transform2D? transform = GetCurrentTransform();
            SetScissorState(false, default);
            BeginFrame((int)graphics.DrawMode, RenderSortMode.Deferred, RenderRasterizerMode.Default, transform);
        }

        internal OpenGLTexture CreateNativeTexture(int width, int height, bool renderTarget)
        {
            return CreateNativeTexture(width, height, renderTarget, GetRgbaUploadFormat());
        }

        private bool IsExtensionPresent(string extension)
        {
            if (RenderEffectApiVersion >= 300)
            {
                return this.gl.IsExtensionPresent(extension);
            }

            // ES 2.0 exposes one space-separated extension string; indexed queries require ES 3.0.
            this.es2Extensions ??= new HashSet<string>((this.gl.GetStringS(StringName.Extensions) ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
            return this.es2Extensions.Contains(extension);
        }

        private uint DetectRenderEffectApiVersion()
        {
            string version = this.gl.GetStringS(StringName.Version) ?? string.Empty;
            Match match = Regex.Match(version, @"OpenGL ES(?:-CM)?\s+(?<major>[0-9]+)\.(?<minor>[0-9]+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            if (match.Success && uint.TryParse(match.Groups["major"].Value, out uint major) && uint.TryParse(match.Groups["minor"].Value, out uint minor))
            {
                return checked(major * 100 + minor * 10);
            }

            return 200;
        }

        private OpenGLTexture CreateNativeTexture(int width, int height, bool renderTarget, TextureUploadFormat uploadFormat, bool storage = false)
        {
            if (!this.host.IsRenderThread)
            {
                return InvokeOnRenderThread(() => CreateNativeTexture(width, height, renderTarget, uploadFormat, storage));
            }

            width = Math.Max(1, width);
            height = Math.Max(1, height);
            if (this.isOpenGLES)
            {
                SubmitPendingDraws();
            }

            uint textureId = this.gl.GenTexture();
            BindTexture2D(textureId);
            this.gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)GLEnum.Linear);
            this.gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)GLEnum.Linear);
            this.gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)GLEnum.ClampToEdge);
            this.gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)GLEnum.ClampToEdge);
            this.gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
            if (storage)
            {
                this.gl.AllocateComputeImage(width, height);
                GLEnum error = this.gl.GetError();
                if (error != 0)
                {
                    this.gl.DeleteTexture(textureId);
                    BindTexture2D(0);
                    throw new InvalidOperationException($"OpenGL storage texture allocation failed: {error}.");
                }
            }
            else if (!uploadFormat.IsCompressed)
            {
                this.gl.TexImage2D(GLEnum.Texture2D, 0, uploadFormat.InternalFormat, (uint)width, (uint)height, 0, uploadFormat.Format, uploadFormat.Type, null);
            }
            else
            {
                uint dataSize = RawTextureFormats.GetDataSize(checked((uint)width), checked((uint)height), 0, uploadFormat.SourceFormat);
                this.gl.CompressedTexImage2D(GLEnum.Texture2D, 0, uploadFormat.InternalFormat, checked((uint)width), checked((uint)height), 0, dataSize, null);
            }

            uint framebufferId = 0;
            if (renderTarget)
            {
                framebufferId = this.gl.GenFramebuffer();
                BindFramebuffer(framebufferId);
                this.gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.ColorAttachment0, GLEnum.Texture2D, textureId, 0);
                GLEnum status = this.gl.CheckFramebufferStatus(GLEnum.Framebuffer);
                BindCurrentFramebuffer();
                if (status != GLEnum.FramebufferComplete)
                {
                    this.gl.DeleteFramebuffer(framebufferId);
                    this.gl.DeleteTexture(textureId);
                    throw new InvalidOperationException($"OpenGL framebuffer is incomplete: {status}");
                }
            }

            return new OpenGLTexture(this, textureId, framebufferId, width, height, renderTarget) { IsStorage = storage };
        }

        internal bool UploadTextureData(OpenGLTexture texture, int x, int y, int width, int height, ReadOnlySpan<byte> rgba)
        {
            return UploadTextureData(texture, x, y, width, height, rgba, GetRgbaUploadFormat(), nameof(rgba));
        }

        private bool UploadTextureData(OpenGLTexture texture, int x, int y, int width, int height, ReadOnlySpan<byte> data, TextureUploadFormat uploadFormat, string paramName)
        {
            if (texture is { MultisampleFramebuffer: not 0 })
                throw new NotSupportedException("Draw into a multisampled scene target to change its pixels.");
            if (texture == null || texture.IsDisposed || width <= 0 || height <= 0)
            {
                return false;
            }

            if (uploadFormat.IsCompressed)
            {
                return UploadCompressedTextureData(texture, x, y, width, height, data, uploadFormat, paramName);
            }

            int byteCount = checked(width * height * uploadFormat.BytesPerPixel);
            if (data.Length < byteCount)
            {
                throw new ArgumentException("Texture upload buffer is smaller than the destination region.", paramName);
            }

            if (!this.host.IsRenderThread)
            {
                byte[] copy = data[..byteCount].ToArray();
                return InvokeOnRenderThread(() => UploadTextureData(texture, x, y, width, height, copy, uploadFormat, paramName));
            }

            SubmitPendingDraws();
            BindTexture2D(texture.TextureId);
            this.gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
            if (texture.IsRenderTarget)
            {
                // OpenGL framebuffer row zero is the bottom of a WindEngine render target.
                int pitch = checked(width * uploadFormat.BytesPerPixel);
                byte[] flipped = System.Buffers.ArrayPool<byte>.Shared.Rent(byteCount);
                try
                {
                    for (int row = 0; row < height; row++)
                        data.Slice(row * pitch, pitch).CopyTo(flipped.AsSpan((height - 1 - row) * pitch));
                    fixed (byte* ptr = flipped)
                        this.gl.TexSubImage2D(GLEnum.Texture2D, 0, x, texture.Height - y - height, (uint)width, (uint)height, uploadFormat.Format, uploadFormat.Type, ptr);
                }
                finally { System.Buffers.ArrayPool<byte>.Shared.Return(flipped); }
            }
            else
            {
                fixed (byte* ptr = data)
                    this.gl.TexSubImage2D(GLEnum.Texture2D, 0, x, y, (uint)width, (uint)height, uploadFormat.Format, uploadFormat.Type, ptr);
            }

            return true;
        }

        private bool UploadCompressedTextureData(OpenGLTexture texture, int x, int y, int width, int height, ReadOnlySpan<byte> data, TextureUploadFormat uploadFormat, string paramName)
        {
            int byteCount = data.Length;
            if (byteCount == 0)
            {
                throw new ArgumentException("Compressed texture upload buffer is empty.", paramName);
            }

            if (!this.host.IsRenderThread)
            {
                byte[] copy = data.ToArray();
                return InvokeOnRenderThread(() => UploadCompressedTextureData(texture, x, y, width, height, copy, uploadFormat, paramName));
            }

            SubmitPendingDraws();
            BindTexture2D(texture.TextureId);
            this.gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
            fixed (byte* ptr = data)
            {
                this.gl.CompressedTexSubImage2D(GLEnum.Texture2D, 0, x, y, (uint)width, (uint)height, uploadFormat.InternalFormat, (uint)byteCount, ptr);
            }

            GLEnum error = this.gl.GetError();
            if (error != GLEnum.NoError)
            {
                Debug.Log(DebugType.Error, $"[OpenGL] Failed to upload compressed raw texture format={uploadFormat.SourceFormat} ({uploadFormat.Name}), size={width}x{height}, bytes={byteCount}, glError={error}. The device may not support this format.");
                return false;
            }

            return true;
        }

        private static byte[] ConvertRgb565ToRgba(ReadOnlySpan<ushort> pixels, int width, int height)
        {
            int pixelCount = checked(width * height);
            byte[] rgba = new byte[checked(pixelCount * 4)];
            int count = Math.Min(pixelCount, pixels.Length);
            for (int i = 0, dst = 0; i < count; i++, dst += 4)
            {
                ushort value = pixels[i];
                byte r = (byte)(((value >> 11) & 0x1F) * 255 / 31);
                byte g = (byte)(((value >> 5) & 0x3F) * 255 / 63);
                byte b = (byte)((value & 0x1F) * 255 / 31);
                rgba[dst] = r;
                rgba[dst + 1] = g;
                rgba[dst + 2] = b;
                rgba[dst + 3] = 255;
            }

            return rgba;
        }

        private static TextureUploadFormat GetRgbaUploadFormat()
        {
            return new TextureUploadFormat((uint)RawTextureFormat.Rgba8888, "RGBA8888", InternalFormat.Rgba, GlPixelFormat.Rgba, PixelType.UnsignedByte, 4, false);
        }

        private static TextureUploadFormat CompressedUploadFormat(uint sourceFormat, string name, int internalFormat)
        {
            return new TextureUploadFormat(sourceFormat, name, (InternalFormat)internalFormat, 0, 0, 0, true);
        }

        private static void AlignCompressedTextureDimensions(ref int width, ref int height, uint sourceFormat, in TextureUploadFormat uploadFormat)
        {
            if (!uploadFormat.IsCompressed || !RawTextureFormats.TryGetInfo(sourceFormat, out RawTextureFormatInfo info) || !info.IsCompressed)
            {
                return;
            }

            uint sourceWidth = checked((uint)Math.Max(1, width));
            uint sourceHeight = checked((uint)Math.Max(1, height));
            info.GetAlignedDimensions(sourceWidth, sourceHeight, out uint alignedWidth, out uint alignedHeight);
            width = checked((int)alignedWidth);
            height = checked((int)alignedHeight);
        }

        private static byte[] ConvertBgraToRgba(ReadOnlySpan<byte> data, int width, int height)
        {
            int byteCount = checked(width * height * 4);
            if (data.Length < byteCount)
            {
                throw new ArgumentException("Texture upload buffer is smaller than the destination region.", nameof(data));
            }

            byte[] rgba = new byte[byteCount];
            for (int offset = 0; offset < byteCount; offset += 4)
            {
                rgba[offset] = data[offset + 2];
                rgba[offset + 1] = data[offset + 1];
                rgba[offset + 2] = data[offset];
                rgba[offset + 3] = data[offset + 3];
            }

            return rgba;
        }

        internal byte[] ReadTextureData(OpenGLTexture texture)
        {
            if (texture == null || texture.IsDisposed)
            {
                return Array.Empty<byte>();
            }

            if (!this.host.IsRenderThread)
            {
                return InvokeOnRenderThread(() => ReadTextureData(texture));
            }

            SubmitPendingDraws();
            byte[] rgba = new byte[checked(texture.Width * texture.Height * 4)];
            if (ReferenceEquals(this.multisampleTarget, texture)) ResolveMultisampleTarget();
            uint framebuffer = texture.FramebufferId;
            bool temporaryFramebuffer = framebuffer == 0;
            if (temporaryFramebuffer)
            {
                framebuffer = this.gl.GenFramebuffer();
                BindFramebuffer(framebuffer);
                this.gl.FramebufferTexture2D(GLEnum.Framebuffer, GLEnum.ColorAttachment0, GLEnum.Texture2D, texture.TextureId, 0);
            }
            else
            {
                BindFramebuffer(framebuffer);
            }

            fixed (byte* ptr = rgba)
            {
                this.gl.ReadPixels(0, 0, (uint)texture.Width, (uint)texture.Height, GlPixelFormat.Rgba, PixelType.UnsignedByte, ptr);
            }

            if (temporaryFramebuffer)
            {
                this.gl.DeleteFramebuffer(framebuffer);
                this.appliedFramebuffer = InvalidStateObject;
            }

            BindCurrentFramebuffer();
            if (texture.IsRenderTarget)
            {
                var pixels = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, int>(rgba.AsSpan());
                for (int row = 0; row < texture.Height / 2; row++)
                {
                    int top = row * texture.Width, bottom = (texture.Height - 1 - row) * texture.Width;
                    for (int x = 0; x < texture.Width; x++)
                        (pixels[top + x], pixels[bottom + x]) = (pixels[bottom + x], pixels[top + x]);
                }
            }
            return rgba;
        }

        internal void SetCurrentContext(HRenderContext context)
        {
            if (this.currentContext == context)
            {
                return;
            }

            SubmitPendingDraws();
            ResolveMultisampleTarget();
            this.currentContext = context;
            OpenGLTexture target = context.IsScreen ? null : GetTexture(context.Image);
            this.multisampleTarget = target is { MultisampleFramebuffer: not 0 } ? target : null;
            this.currentTransform = GetCurrentTransform();
            this.currentTransformStackVersion = Context.TransformStackVersion;
            this.cachedBatchClipValid = false;
            BindCurrentFramebuffer();
        }

        internal void Clear(Color color)
        {
            SubmitPendingDraws();
            this.multisampleDirty |= this.multisampleTarget != null;
            ApplyScissor(this.currentScissorEnabled, this.currentScissorRect);
            this.gl.ClearColor(ToFloat(color.Red), ToFloat(color.Green), ToFloat(color.Blue), ToFloat(color.Alpha));
            this.gl.Clear(ClearBufferMask.ColorBufferBit);
        }

        internal void ClearRect(Rect rect)
        {
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            rect = Context.MapOutputClearRect(this.currentContext, rect);

            SubmitPendingDraws();
            this.multisampleDirty |= this.multisampleTarget != null;
            bool oldScissor = this.currentScissorEnabled;
            Rect oldRect = this.currentScissorRect;
            ApplyScissor(true, rect);
            this.gl.ClearColor(0f, 0f, 0f, 0f);
            this.gl.Clear(ClearBufferMask.ColorBufferBit);
            ApplyScissor(oldScissor, oldRect);
        }

        internal bool ConfigureBatch(OpenGLPrimitiveType primitiveType, Image textureImage, int drawMode, Rect? clipRect, float offsetX, float offsetY)
        {
            // Some OpenGL ES 2.0 drivers corrupt indexed draws targeting a texture-backed FBO.
            // Reanimation caches retain that corruption, so use non-indexed triangles offscreen.
            if (this.isOpenGLES && primitiveType == OpenGLPrimitiveType.IndexedQuads && !IsScreenTarget)
            {
                primitiveType = OpenGLPrimitiveType.Triangles;
            }

            OpenGLTexture texture = textureImage == null ? null : GetTexture(textureImage);
            bool additive = drawMode == (int)DrawMode.Additive;
            // Additive is encoded in vertex alpha and uses the normal blend state.
            drawMode = additive ? (int)DrawMode.Normal : drawMode;
            bool scissorEnabled = clipRect.HasValue;
            ulong transformStackVersion = Context.TransformStackVersion;
            if (this.currentTransformStackVersion != transformStackVersion)
            {
                this.currentTransform = GetCurrentTransform();
                this.currentTransformStackVersion = transformStackVersion;
                this.cachedBatchClipValid = false;
            }

            this.currentOffsetX = offsetX;
            this.currentOffsetY = offsetY;
            Rect scissorRect = default;
            if (scissorEnabled)
            {
                Rect sourceClip = clipRect.Value;
                Image target = this.currentContext.Image;
                if (this.cachedBatchClipValid && this.cachedBatchClipSource == sourceClip && ReferenceEquals(this.cachedBatchClipTarget, target))
                {
                    scissorRect = this.cachedBatchDeviceClip;
                }
                else
                {
                    scissorRect = OpenGLRenderDevice.GetDeviceClipRect(Context, sourceClip, this.currentContext, this.currentTransform);
                    this.cachedBatchClipValid = true;
                    this.cachedBatchClipSource = sourceClip;
                    this.cachedBatchDeviceClip = scissorRect;
                    this.cachedBatchClipTarget = target;
                }
            }

            if (this.currentPrimitiveType != primitiveType || !ReferenceEquals(this.currentTexture, texture) || this.currentDrawMode != drawMode || this.currentScissorEnabled != scissorEnabled || (scissorEnabled && this.currentScissorRect != scissorRect))
            {
                FlushBatch();
                this.currentPrimitiveType = primitiveType;
                this.currentTexture = texture;
                this.currentDrawMode = drawMode;
                SetScissorState(scissorEnabled, scissorRect);
            }

            this.currentAdditive = additive;
            if (primitiveType == OpenGLPrimitiveType.IndexedQuads && this.batchStartVertex == this.vertexCount)
            {
                AlignQuadBatchStart();
            }

            return !scissorEnabled || !scissorRect.IsEmpty();
        }

        internal void AddQuad(Image image, FRect destination, Rect source, Color color, bool extraOffset, bool sourceOffsetsUsed, OpenGLBatchEffects effects, bool additive, Transform2D? localTransform = null, Vector2 center = default)
        {
            if (image == null || source.Width <= 0 || source.Height <= 0 || destination.Width == 0.0 || destination.Height == 0.0)
            {
                return;
            }

            OpenGLTexture texture = GetTexture(image);
            this.currentTexture = texture;
            this.currentAdditive = additive;
            if (extraOffset)
            {
                destination.X -= this.currentOffsetX;
                destination.Y -= this.currentOffsetY;
            }

            float sx = source.X;
            float sy = source.Y;
            if (sourceOffsetsUsed)
            {
                sx = source.X + image.S / image.InvScale;
                sy = source.Y + image.T / image.InvScale;
            }

            bool mirrorX = (effects & OpenGLBatchEffects.MirrorHorizontally) != 0;
            bool mirrorY = (effects & OpenGLBatchEffects.MirrorVertically) != 0;
            float u1 = (sx + (mirrorX ? source.Width : 0)) / image.TextureWidth * image.InvScale;
            float u2 = (sx + (mirrorX ? 0 : source.Width)) / image.TextureWidth * image.InvScale;
            float v1 = (sy + (mirrorY ? source.Height : 0)) / image.TextureHeight * image.InvScale;
            float v2 = (sy + (mirrorY ? 0 : source.Height)) / image.TextureHeight * image.InvScale;
            if (texture.IsRenderTarget)
            {
                v1 = 1.0f - v1;
                v2 = 1.0f - v2;
            }

            VertexColor vertexColor = ToVertexColor(color, additive);
            if (this.currentPrimitiveType == OpenGLPrimitiveType.IndexedQuads)
            {
                if (this.vertexCount > MaxQuadIndexVertices - 4)
                {
                    SubmitPendingDraws();
                }

                AlignQuadBatchStart();
                int baseIndex = this.vertexCount;
                EnsureVertexCapacity(4);
                EnsureQuadIndexCapacity(this.vertexCount + 4);
                AddTexturedVertex((float)destination.X, (float)destination.Y, u1, v1, vertexColor, localTransform, center);
                AddTexturedVertex((float)(destination.X + destination.Width), (float)destination.Y, u2, v1, vertexColor, localTransform, center);
                AddTexturedVertex((float)destination.X, (float)(destination.Y + destination.Height), u1, v2, vertexColor, localTransform, center);
                AddTexturedVertex((float)(destination.X + destination.Width), (float)(destination.Y + destination.Height), u2, v2, vertexColor, localTransform, center);
                if (this.vertexCount - baseIndex != 4)
                {
                    throw new InvalidOperationException("Unexpected OpenGL indexed quad vertex count.");
                }

                return;
            }

            int triangleBaseIndex = this.vertexCount;
            EnsureVertexCapacity(6);
            AddTexturedVertex((float)destination.X, (float)destination.Y, u1, v1, vertexColor, localTransform, center);
            AddTexturedVertex((float)(destination.X + destination.Width), (float)destination.Y, u2, v1, vertexColor, localTransform, center);
            AddTexturedVertex((float)destination.X, (float)(destination.Y + destination.Height), u1, v2, vertexColor, localTransform, center);
            AddTexturedVertex((float)(destination.X + destination.Width), (float)destination.Y, u2, v1, vertexColor, localTransform, center);
            AddTexturedVertex((float)(destination.X + destination.Width), (float)(destination.Y + destination.Height), u2, v2, vertexColor, localTransform, center);
            AddTexturedVertex((float)destination.X, (float)(destination.Y + destination.Height), u1, v2, vertexColor, localTransform, center);
            if (this.vertexCount - triangleBaseIndex != 6)
            {
                throw new InvalidOperationException("Unexpected OpenGL quad triangle vertex count.");
            }
        }

        internal void AddQuadVertices(Span<TriVertex> sourceVertices, Color? overrideColor)
        {
            if (sourceVertices.Length < 4)
            {
                return;
            }

            // ConfigureBatch preserves the non-indexed fallback for texture-backed FBOs.
            bool indexed = this.currentPrimitiveType == OpenGLPrimitiveType.IndexedQuads;
            if (indexed)
            {
                if (this.vertexCount > MaxQuadIndexVertices - 4)
                {
                    SubmitPendingDraws();
                }

                AlignQuadBatchStart();
                EnsureQuadIndexCapacity(this.vertexCount + 4);
            }

            int count = indexed ? 4 : 6;
            EnsureVertexCapacity(count);
            ReadOnlySpan<int> triangleIndices = [0, 1, 2, 1, 3, 2];
            bool flipY = this.currentTexture?.IsRenderTarget == true;
            VertexColor defaultColor = ToVertexColor(overrideColor ?? Color.White, this.currentAdditive);
            for (int i = 0; i < count; i++)
            {
                TriVertex vertex = sourceVertices[indexed ? i : triangleIndices[i]];
                VertexColor color = vertex.Color != 0 ? ToPackedVertexColor(vertex.Color, this.currentAdditive) : defaultColor;
                AddTexturedVertex(vertex.X, vertex.Y, vertex.U, flipY ? 1.0f - vertex.V : vertex.V, color);
            }
        }

        internal void AddTriVertices(Span<TriVertex> sourceVertices, int triangleCount, Color? overrideColor)
        {
            int count = Math.Min(sourceVertices.Length, triangleCount * 3);
            EnsureVertexCapacity(count);
            bool flipY = this.currentTexture?.IsRenderTarget == true;
            for (int i = 0; i < count; i++)
            {
                TriVertex vertex = sourceVertices[i];
                VertexColor color = vertex.Color != 0 ? ToPackedVertexColor(vertex.Color, this.currentAdditive) : ToVertexColor(overrideColor ?? Color.White, this.currentAdditive);
                AddTexturedVertex(vertex.X, vertex.Y, vertex.U, flipY ? 1.0f - vertex.V : vertex.V, color);
            }
        }

        internal void AddColorVertex(float x, float y, Color color, bool halfPixelOffset = false)
        {
            EnsureVertexCapacity(1);
            VertexColor vertexColor = ToVertexColor(color, this.currentAdditive);
            AddVertex(x, y, 0f, 0f, vertexColor, halfPixelOffset);
        }

        internal OpenGLDeviceImage GetWhitePixelImage()
        {
            if (this.whitePixel != null && !this.whitePixel.IsDisposed)
            {
                return this.whitePixel;
            }

            this.whitePixel = (OpenGLDeviceImage)CreateImage(1, 1);
            UploadTextureData(this.whitePixel.Texture, 0, 0, 1, 1, new byte[] { 255, 255, 255, 255 });
            return this.whitePixel;
        }

        internal void SetRenderEffectState(RenderEffectPass pass, in RenderEffectParameterSnapshot parameters, HRenderContext context)
        {
            FlushBatch();
            this.activeRenderEffectPass = pass;
            this.effectTextures = pass?.TextureSlots ?? [];
            this.activeRenderEffectParameters = parameters;
            this.activeRenderEffectContext = context;
            this.activeRenderEffectProgram = 0;
            if (pass != null)
            {
                TryGetRenderEffectProgram(pass, out this.activeRenderEffectProgram);
            }
        }

        internal static OpenGLTexture GetTexture(Image image)
        {
            if (image?.GetRenderSource() is not OpenGLDeviceImage deviceImage || deviceImage.Texture == null)
            {
                throw new ArgumentException("Expected an OpenGL device image.", nameof(image));
            }

            return deviceImage.Texture;
        }

        private static TextureRegion GetTextureRegion(Image image, OpenGLTexture texture)
        {
            int sourceX = 0;
            int sourceY = 0;
            Image renderSource = image.GetRenderSource();
            Image current = image;
            int depth = 0;
            while (current != null && depth++ < 32)
            {
                sourceX += current.S;
                sourceY += current.T;
                if (ReferenceEquals(current, renderSource))
                {
                    break;
                }

                current = current.ParentImage;
            }

            float invScale = image.InvScale > 0f ? image.InvScale : 1f;
            return new TextureRegion(sourceX / (float)texture.Width, sourceY / (float)texture.Height, image.GetWidth() * invScale / texture.Width, image.GetHeight() * invScale / texture.Height, 1.0f / texture.Width, 1.0f / texture.Height, texture.IsRenderTarget ? 1f : 0f);
        }

        internal void DeleteTexture(OpenGLTexture texture)
        {
            if (!this.host.IsRenderThread)
            {
                InvokeOnRenderThread(() => DeleteTexture(texture));
                return;
            }

            SubmitPendingDraws();
            if (currentContext.ContainsNativeTarget(texture)) RenderDevice.SetCurrentContext(HRenderContext.Screen);
            if (texture.MultisampleFramebuffer != 0)
            {
                this.gl.DeleteFramebuffer(texture.MultisampleFramebuffer);
                this.gl.DeleteRenderbuffer(texture.MultisampleColor);
            }
            if (texture.DepthBufferId != 0)
            {
                this.gl.DeleteRenderbuffer(texture.DepthBufferId);
                texture.DepthBufferId = 0;
            }
            if (texture.FramebufferId != 0)
            {
                this.gl.DeleteFramebuffer(texture.FramebufferId);
                if (this.appliedFramebuffer == texture.FramebufferId)
                {
                    this.appliedFramebuffer = InvalidStateObject;
                }
            }

            if (texture.TextureId != 0)
            {
                this.gl.DeleteTexture(texture.TextureId);
                if (this.appliedTexture2D == texture.TextureId)
                {
                    this.appliedTexture2D = InvalidStateObject;
                }
            }
        }

        private void ValidateDeviceCapabilities()
        {
            int majorVersion = this.gl.GetInteger(GLEnum.MajorVersion);
            int minorVersion = this.gl.GetInteger(GLEnum.MinorVersion);
            if (majorVersion < 3 || (majorVersion == 3 && minorVersion < 2))
            {
                throw new NotSupportedException($"OpenGL 3.2 Core is required, but the current context is OpenGL {majorVersion}.{minorVersion}.");
            }

            Debug.Log(DebugType.Info, $"[OpenGL] Initialized OpenGL {majorVersion}.{minorVersion} Core ({this.gl.GetStringS(StringName.Renderer)}).");
        }

        private void InitializeDeviceObjects()
        {
            this.program = this.isOpenGLES ? CreateGlesProgram() : CreateProgram();
            if (!this.isOpenGLES)
            {
                this.vertexArray = this.gl.GenVertexArray();
                this.gl.BindVertexArray(this.vertexArray);
            }

            this.vertexBuffer = this.gl.GenBuffer();
            this.quadIndexBuffer = this.gl.GenBuffer();
            if (RenderEffectApiVersion >= 300)
            {
                this.renderEffectConstantBuffer = this.gl.GenBuffer();
                this.gl.BindBuffer(GLEnum.UniformBuffer, this.renderEffectConstantBuffer);
                this.gl.BufferData(GLEnum.UniformBuffer, RenderEffectParameterSnapshot.Capacity * sizeof(float), null, GLEnum.DynamicDraw);
                this.gl.BindBufferBase(GLEnum.UniformBuffer, 1, this.renderEffectConstantBuffer);
            }

            UseProgram(this.program);
            this.textureLocation = this.gl.GetUniformLocation(this.program, "uTexture");
            this.useTextureLocation = this.gl.GetUniformLocation(this.program, "uUseTexture");
            this.gl.Uniform1(this.textureLocation, 0);
            UseProgram(this.program);
            ConfigureVertexLayout();
            EnsureQuadIndexCapacity(MaxVertices);
            this.gl.Enable(EnableCap.Blend);
            this.gl.BlendFuncSeparate(GLEnum.One, GLEnum.OneMinusSrcAlpha, GLEnum.One, GLEnum.OneMinusSrcAlpha);
            this.gl.Disable(EnableCap.DepthTest);
            this.gl.Disable(EnableCap.CullFace);
            SetViewport(BackBufferWidth, BackBufferHeight);
            UpdateVertexProjection();
            // 无纹理特效也需要备用纹理，避免在提交绘制时上传纹理并重入当前批次。
            GetWhitePixelImage();
        }

        private uint LinkProgram(uint vertexShader, uint fragmentShader, string name, bool skin = false)
        {
            uint createdProgram = this.gl.CreateProgram();
            this.gl.AttachShader(createdProgram, vertexShader);
            this.gl.AttachShader(createdProgram, fragmentShader);
            this.gl.BindAttribLocation(createdProgram, 0, "aPosition");
            this.gl.BindAttribLocation(createdProgram, 1, "aTexCoord");
            this.gl.BindAttribLocation(createdProgram, 2, "aColor");
            this.gl.BindAttribLocation(createdProgram, 5, "aAdditive");
            if (skin)
            {
                this.gl.BindAttribLocation(createdProgram, 3, "aJoints");
                this.gl.BindAttribLocation(createdProgram, 4, "aWeights");
            }
            this.gl.BindAttribLocation(createdProgram, 0, "in_POSITION0");
            this.gl.BindAttribLocation(createdProgram, 1, "in_TEXCOORD0");
            this.gl.BindAttribLocation(createdProgram, 2, "in_COLOR0");
            this.gl.LinkProgram(createdProgram);
            if (this.gl.GetProgram(createdProgram, ProgramPropertyARB.LinkStatus) == 0)
            {
                string info = this.gl.GetProgramInfoLog(createdProgram);
                this.gl.DeleteProgram(createdProgram);
                throw new InvalidOperationException(name + " link failed: " + info);
            }

            this.gl.DeleteShader(vertexShader);
            this.gl.DeleteShader(fragmentShader);
            return createdProgram;
        }

        private uint CompileShader(ShaderType shaderType, string source)
        {
            uint shader = this.gl.CreateShader(shaderType);
            this.gl.ShaderSource(shader, source);
            this.gl.CompileShader(shader);
            if (this.gl.GetShader(shader, ShaderParameterName.CompileStatus) == 0)
            {
                string info = this.gl.GetShaderInfoLog(shader);
                this.gl.DeleteShader(shader);
                throw new InvalidOperationException($"{shaderType} compilation failed: {info}");
            }

            return shader;
        }

        private bool TryGetRenderEffectProgram(RenderEffectPass pass, out uint effectProgram)
        {
            if (this.renderEffectPrograms.TryGetValue(pass, out effectProgram))
            {
                return true;
            }

            WindFxShader vertexShader = pass.VertexShader;
            WindFxShader pixelShader = pass.PixelShader;
            if (!IsOpenGLRenderEffectShader(vertexShader, WindFxShaderStage.Vertex) || !IsOpenGLRenderEffectShader(pixelShader, WindFxShaderStage.Fragment))
            {
                effectProgram = 0;
                return false;
            }

            uint compiledVertexShader = 0;
            uint compiledPixelShader = 0;
            try
            {
                compiledVertexShader = CompileShader(ShaderType.VertexShader, PrepareRenderEffectShaderSource(vertexShader.GetSourceText()));
                compiledPixelShader = CompileShader(ShaderType.FragmentShader, PrepareRenderEffectShaderSource(pixelShader.GetSourceText()));
                effectProgram = LinkProgram(compiledVertexShader, compiledPixelShader, $"OpenGL render-effect pass '{pass.Definition.Name}'");
                compiledVertexShader = 0;
                compiledPixelShader = 0;
                this.renderEffectPrograms.Add(pass, effectProgram);
                this.renderEffectUniforms.Add(effectProgram, CreateRenderEffectUniforms(effectProgram, pass));
                UseProgram(effectProgram);
                SetFirstSamplerUniform(effectProgram, "SourceTexture", "SourceTexture_0", "uTexture");
                foreach (var binding in pass.PixelShader.Parameters)
                {
                    if (binding.Type != WindFxParameterType.Texture || binding.Binding < 0) continue;
                    int location = this.gl.GetUniformLocation(effectProgram, binding.Name);
                    if (location >= 0) this.gl.Uniform1(location, binding.Binding);
                }
                BindAllUniformBlocks(effectProgram);
                UseProgram(this.program);
                return true;
            }
            catch (Exception exception)
            {
                if (compiledPixelShader != 0)
                {
                    this.gl.DeleteShader(compiledPixelShader);
                }

                if (compiledVertexShader != 0)
                {
                    this.gl.DeleteShader(compiledVertexShader);
                }

                Debug.Log(DebugType.Warn, $"[OpenGL] Failed to create render-effect program for pass '{pass.Definition.Name}': {exception.Message}");
                effectProgram = 0;
                return false;
            }
        }

        private void SetFirstSamplerUniform(uint effectProgram, params string[] names)
        {
            foreach (string name in names)
            {
                int location = this.gl.GetUniformLocation(effectProgram, name);
                if (location >= 0)
                {
                    this.gl.Uniform1(location, 0);
                    return;
                }
            }
        }

        private void BindAllUniformBlocks(uint effectProgram)
        {
            if (RenderEffectApiVersion < 300)
            {
                return;
            }

            int blockCount = this.gl.GetProgram(effectProgram, ProgramPropertyARB.ActiveUniformBlocks);
            for (uint blockIndex = 0; blockIndex < blockCount; blockIndex++)
            {
                this.gl.UniformBlockBinding(effectProgram, blockIndex, 1);
            }
        }

        private RenderEffectUniform[] CreateRenderEffectUniforms(uint effectProgram, RenderEffectPass pass)
        {
            List<RenderEffectUniform> uniforms = [];
            HashSet<string> names = new(StringComparer.Ordinal);
            foreach (WindFxShaderParameter parameter in pass.VertexShader.Parameters.Concat(pass.PixelShader.Parameters))
            {
                if (parameter.Offset < 0 || parameter.Size <= 0 || !names.Add(parameter.Name))
                {
                    continue;
                }

                int location = this.gl.GetUniformLocation(effectProgram, parameter.Name);
                if (location >= 0)
                {
                    uniforms.Add(new RenderEffectUniform(location, parameter.Type, parameter.Offset / sizeof(float)));
                }
            }

            return uniforms.ToArray();
        }

        private bool ApplyRenderEffectUniforms(uint effectProgram, in RenderEffectParameterSnapshot constants)
        {
            if (!this.renderEffectUniforms.TryGetValue(effectProgram, out RenderEffectUniform[] uniforms) || uniforms.Length == 0)
            {
                return false;
            }

            float* matrix = stackalloc float[16];
            ReadOnlySpan<float> values = constants;
            foreach (RenderEffectUniform uniform in uniforms)
            {
                if (!uniform.Cache.Update(values.Slice(uniform.Offset, uniform.ComponentCount)))
                {
                    continue;
                }

                switch (uniform.Type)
                {
                    case WindFxParameterType.Float:
                        this.gl.Uniform1(uniform.Location, constants[uniform.Offset]);
                        break;
                    case WindFxParameterType.Int:
                        this.gl.Uniform1(uniform.Location, (int)constants[uniform.Offset]);
                        break;
                    case WindFxParameterType.Vector2:
                        this.gl.Uniform2(uniform.Location, constants[uniform.Offset], constants[uniform.Offset + 1]);
                        break;
                    case WindFxParameterType.Vector3:
                        this.gl.Uniform3(uniform.Location, constants[uniform.Offset], constants[uniform.Offset + 1], constants[uniform.Offset + 2]);
                        break;
                    case WindFxParameterType.Vector4:
                        this.gl.Uniform4(uniform.Location, constants[uniform.Offset], constants[uniform.Offset + 1], constants[uniform.Offset + 2], constants[uniform.Offset + 3]);
                        break;
                    case WindFxParameterType.Matrix4x4:
                        for (int row = 0; row < 4; row++)
                        {
                            for (int column = 0; column < 4; column++)
                            {
                                matrix[column * 4 + row] = constants[uniform.Offset + row * 4 + column];
                            }
                        }

                        this.gl.UniformMatrix4(uniform.Location, 1, false, matrix);
                        break;
                }
            }

            return true;
        }

        private static string PrepareRenderEffectShaderSource(string source)
        {
            return Regex.Replace(source, @"layout\s*\(\s*binding\s*=\s*\d+\s*\)\s*", string.Empty, RegexOptions.CultureInvariant);
        }

        private bool IsOpenGLRenderEffectShader(WindFxShader shader, WindFxShaderStage stage)
        {
            return shader != null && shader.Stage == stage && shader.CodeKind == WindFxShaderCodeKind.Source && (this.isOpenGLES ? MatchesBackend(shader.Backend, "opengles") : string.Equals(shader.Backend, "opengl", StringComparison.OrdinalIgnoreCase)) && string.Equals(shader.Format, this.isOpenGLES ? "glsl-es" : "glsl", StringComparison.OrdinalIgnoreCase);
        }

        private static bool MatchesBackend(string backends, string expected)
        {
            return Array.Exists(backends.Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), backend => string.Equals(backend, expected, StringComparison.OrdinalIgnoreCase));
        }

        private void AddTexturedVertex(float x, float y, float u, float v, VertexColor color, Transform2D? localTransform = null, Vector2 center = default)
        {
            AddVertex(x, y, u, v, color, false, localTransform, center);
        }

        private void AddVertex(float x, float y, float u, float v, VertexColor color, bool halfPixelOffset, Transform2D? localTransform = null, Vector2 center = default)
        {
            x += this.currentOffsetX;
            y += this.currentOffsetY;
            if (localTransform.HasValue)
            {
                Vector2 transformed = localTransform.Value.Transform(new Vector2(x - center.X, y - center.Y));
                x = transformed.X;
                y = transformed.Y;
            }

            if (this.currentTransform.HasValue)
            {
                Vector2 transformed = this.currentTransform.Value.Transform(new Vector2(x, y));
                x = transformed.X;
                y = transformed.Y;
            }

            if (halfPixelOffset)
            {
                x -= 0.5f;
                y -= 0.5f;
            }

            float ndcX = x * this.vertexProjectionScaleX + this.vertexProjectionOffsetX;
            float ndcY = y * this.vertexProjectionScaleY + this.vertexProjectionOffsetY;
            this.vertices[this.vertexCount++] = new GLVertex(ndcX, ndcY, u, v, color.R, color.G, color.B, color.A);
        }

        private void EnsureVertexCapacity(int required)
        {
            int requiredCapacity = checked(this.vertexCount + required);
            if (requiredCapacity <= this.vertices.Length)
            {
                return;
            }

            int newCapacity = this.vertices.Length;
            while (newCapacity < requiredCapacity)
            {
                newCapacity = checked(newCapacity * 2);
            }

            Array.Resize(ref this.vertices, newCapacity);
        }

        private void AlignQuadBatchStart()
        {
            if (this.batchStartVertex != this.vertexCount)
            {
                return;
            }

            int padding = (4 - (this.vertexCount & 3)) & 3;
            if (padding == 0)
            {
                return;
            }

            EnsureVertexCapacity(padding);
            Array.Clear(this.vertices, this.vertexCount, padding);
            this.vertexCount += padding;
            this.batchStartVertex = this.vertexCount;
        }

        private void EnsureQuadIndexCapacity(int requiredVertices)
        {
            if (requiredVertices <= this.quadIndexVertexCapacity)
            {
                return;
            }

            int newCapacity = Math.Max(MaxVertices, this.quadIndexVertexCapacity);
            while (newCapacity < requiredVertices)
            {
                newCapacity = checked(newCapacity * 2);
            }

            newCapacity = Math.Min(MaxQuadIndexVertices, newCapacity);
            newCapacity -= newCapacity & 3;
            int quadCount = newCapacity / 4;
            ushort[] indices = new ushort[checked(quadCount * 6)];
            for (int quad = 0; quad < quadCount; quad++)
            {
                int vertex = quad * 4;
                int index = quad * 6;
                indices[index] = (ushort)vertex;
                indices[index + 1] = (ushort)(vertex + 1);
                indices[index + 2] = (ushort)(vertex + 2);
                indices[index + 3] = (ushort)(vertex + 1);
                indices[index + 4] = (ushort)(vertex + 3);
                indices[index + 5] = (ushort)(vertex + 2);
            }

            BindElementArrayBuffer(this.quadIndexBuffer);
            fixed (ushort* ptr = indices)
            {
                this.gl.BufferData(GLEnum.ElementArrayBuffer, (nuint)(indices.Length * sizeof(ushort)), ptr, GLEnum.StaticDraw);
            }

            this.quadIndexVertexCapacity = newCapacity;
        }

        private void EnsurePendingDrawCommandCapacity()
        {
            if (this.pendingDrawCommandCount < this.pendingDrawCommands.Length)
            {
                return;
            }

            Array.Resize(ref this.pendingDrawCommands, checked(this.pendingDrawCommands.Length * 2));
        }

        private void EnsureRenderEffectParameterSnapshotCapacity()
        {
            if (this.renderEffectParameterSnapshotCount >= this.renderEffectParameterSnapshots.Length)
            {
                Array.Resize(ref this.renderEffectParameterSnapshots, checked(this.renderEffectParameterSnapshots.Length * 2));
            }
        }

        private void FlushBatch()
        {
            int count = this.vertexCount - this.batchStartVertex;
            if (count == 0)
            {
                return;
            }

            if (this.currentPrimitiveType == OpenGLPrimitiveType.IndexedQuads && (count & 3) != 0)
            {
                throw new InvalidOperationException("OpenGL indexed quad batches must contain a multiple of four vertices.");
            }

            bool renderEffectActive = this.activeRenderEffectPass != null && this.activeRenderEffectProgram != 0 && this.currentContext == this.activeRenderEffectContext;
            if (!renderEffectActive && this.pendingDrawCommandCount > 0)
            {
                ref PendingDrawCommand previous = ref this.pendingDrawCommands[this.pendingDrawCommandCount - 1];
                if (previous.RenderEffectPass == null && previous.FirstVertex + previous.VertexCount == this.batchStartVertex && previous.PrimitiveType == this.currentPrimitiveType && ReferenceEquals(previous.Texture, this.currentTexture) && previous.DrawMode == this.currentDrawMode && previous.ScissorEnabled == this.currentScissorEnabled && (!this.currentScissorEnabled || previous.ScissorRect == this.currentScissorRect))
                {
                    previous.VertexCount += count;
                    this.batchStartVertex = this.vertexCount;
                    return;
                }
            }

            EnsurePendingDrawCommandCapacity();
            int parameterSnapshotIndex = -1;
            if (renderEffectActive)
            {
                EnsureRenderEffectParameterSnapshotCapacity();
                parameterSnapshotIndex = this.renderEffectParameterSnapshotCount++;
                this.renderEffectParameterSnapshots[parameterSnapshotIndex] = this.activeRenderEffectParameters;
            }

            this.pendingDrawCommands[this.pendingDrawCommandCount++] = new PendingDrawCommand
            {
                RenderEffectPass = renderEffectActive ? this.activeRenderEffectPass : null,
                EffectTextures = renderEffectActive ? this.effectTextures : null,
                RenderEffectProgram = renderEffectActive ? this.activeRenderEffectProgram : 0,
                RenderEffectParameterSnapshotIndex = parameterSnapshotIndex,
                FirstVertex = this.batchStartVertex,
                VertexCount = count,
                PrimitiveType = this.currentPrimitiveType,
                Texture = this.currentTexture,
                DrawMode = this.currentDrawMode,
                ScissorEnabled = this.currentScissorEnabled,
                ScissorRect = this.currentScissorRect
            };
            this.batchStartVertex = this.vertexCount;
        }

        private void SubmitPendingDraws()
        {
            FlushBatch();
            if (this.pendingDrawCommandCount == 0)
            {
                return;
            }

            EndMeshDrawing();
            this.multisampleDirty |= this.multisampleTarget != null;
            int gpuFirstVertex = UploadVertices(this.vertexCount);
            if (this.isOpenGLES)
            {
                ApplyVertexLayout(gpuFirstVertex);
                gpuFirstVertex = 0;
            }

            for (int i = 0; i < this.pendingDrawCommandCount; i++)
            {
                ExecutePendingDraw(this.pendingDrawCommands[i], gpuFirstVertex);
            }

            Array.Clear(this.pendingDrawCommands, 0, this.pendingDrawCommandCount);
            this.pendingDrawCommandCount = 0;
            this.renderEffectParameterSnapshotCount = 0;
            this.vertexCount = 0;
            this.batchStartVertex = 0;
        }

        private void ExecutePendingDraw(in PendingDrawCommand command, int baseVertex)
        {
            ApplyScissor(command.ScissorEnabled, command.ScissorRect);
            ApplyBlendMode(command.DrawMode);
            if (command.RenderEffectPass != null)
            {
                UseProgram(command.RenderEffectProgram);
                OpenGLTexture texture = command.Texture ?? this.whitePixel.Texture;
                var slots = command.EffectTextures;
                for (int i = 0; i < slots.Length; i++)
                {
                    var extra = slots[i] != null ? GetTexture(slots[i]) : i == 0 ? texture : this.whitePixel.Texture;
                    if (extra.Owner != this || extra.IsDisposed) throw new ArgumentException("Invalid effect texture.");
                    for (int j = 0; j < currentContext.TargetCount; j++)
                        if (currentContext.GetTarget(j) is Image target && ReferenceEquals(GetTexture(target), extra))
                            throw new InvalidOperationException("Cannot sample an active render attachment.");
                    if (i == 0) texture = extra;
                    else
                    {
                        this.gl.ActiveTexture(i);
                        this.gl.BindTexture(GLEnum.Texture2D, extra.TextureId);
                        this.gl.ActiveTexture(0);
                    }
                }
                BindTexture2D(texture.TextureId);
                ref readonly RenderEffectParameterSnapshot constants = ref this.renderEffectParameterSnapshots[command.RenderEffectParameterSnapshotIndex];
                if (!ApplyRenderEffectUniforms(command.RenderEffectProgram, constants) && this.renderEffectConstantBuffer != 0 && this.effectBufferCache.Update(constants))
                {
                    this.gl.BindBuffer(GLEnum.UniformBuffer, this.renderEffectConstantBuffer);
                    fixed (RenderEffectParameterSnapshot* source = &constants)
                    {
                        this.gl.BufferSubData(GLEnum.UniformBuffer, 0, RenderEffectParameterSnapshot.Capacity * sizeof(float), source);
                    }

                    this.gl.BindBufferBase(GLEnum.UniformBuffer, 1, this.renderEffectConstantBuffer);
                }

                if (command.PrimitiveType == OpenGLPrimitiveType.IndexedQuads)
                {
                    int firstIndex = checked(command.FirstVertex / 4 * 6);
                    int indexCount = checked(command.VertexCount / 4 * 6);
                    BindElementArrayBuffer(this.quadIndexBuffer);
                    DrawIndexedQuads(PrimitiveType.Triangles, (uint)indexCount, DrawElementsType.UnsignedShort, (void*)(firstIndex * sizeof(ushort)), baseVertex);
                    return;
                }

                this.gl.DrawArrays(command.PrimitiveType == OpenGLPrimitiveType.Lines ? PrimitiveType.Lines : PrimitiveType.Triangles, baseVertex + command.FirstVertex, (uint)command.VertexCount);
                return;
            }

            UseProgram(this.program);
            int useTextureValue = command.Texture != null ? 1 : 0;
            if (this.appliedUseTexture != useTextureValue)
            {
                this.gl.Uniform1(this.useTextureLocation, useTextureValue);
                this.appliedUseTexture = useTextureValue;
            }

            if (command.Texture != null)
            {
                BindTexture2D(command.Texture.TextureId);
            }

            if (command.PrimitiveType == OpenGLPrimitiveType.IndexedQuads)
            {
                int firstIndex = checked(command.FirstVertex / 4 * 6);
                int indexCount = checked(command.VertexCount / 4 * 6);
                BindElementArrayBuffer(this.quadIndexBuffer);
                DrawIndexedQuads(PrimitiveType.Triangles, (uint)indexCount, DrawElementsType.UnsignedShort, (void*)(firstIndex * sizeof(ushort)), baseVertex);
                return;
            }

            this.gl.DrawArrays(command.PrimitiveType == OpenGLPrimitiveType.Lines ? PrimitiveType.Lines : PrimitiveType.Triangles, baseVertex + command.FirstVertex, (uint)command.VertexCount);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void DrawIndexedQuads(PrimitiveType primitive, uint count, DrawElementsType type, void* indices, int baseVertex)
        {
            if (this.isOpenGLES)
            {
                this.gl.DrawElements(primitive, count, type, indices);
            }
            else
            {
                this.gl.DrawElementsBaseVertex(primitive, count, type, indices, baseVertex);
            }
        }

        private void ApplyBlendMode(int drawMode)
        {
            if (this.appliedDrawMode == drawMode)
            {
                return;
            }

            switch ((DrawMode)drawMode)
            {
                case DrawMode.Multiply:
                    this.gl.BlendFuncSeparate(GLEnum.DstColor, GLEnum.OneMinusSrcAlpha, GLEnum.One, GLEnum.OneMinusSrcAlpha);
                    break;
                case DrawMode.SourceAlphaDestinationAlpha:
                    this.gl.BlendFuncSeparate(GLEnum.One, GLEnum.DstAlpha, GLEnum.SrcAlpha, GLEnum.DstAlpha);
                    break;
                case DrawMode.Screen:
                    this.gl.BlendFuncSeparate(GLEnum.One, GLEnum.OneMinusSrcColor, GLEnum.One, GLEnum.OneMinusSrcAlpha);
                    break;
                default:
                    this.gl.BlendFuncSeparate(GLEnum.One, GLEnum.OneMinusSrcAlpha, GLEnum.One, GLEnum.OneMinusSrcAlpha);
                    break;
            }

            this.appliedDrawMode = drawMode;
        }

        private int UploadVertices(int count)
        {
            BindArrayBuffer(this.vertexBuffer);
            if (count > this.vertexBufferCapacity)
            {
                int newCapacity = this.vertexBufferCapacity;
                while (newCapacity < count)
                {
                    newCapacity = checked(newCapacity * 2);
                }

                this.vertexBufferCapacity = newCapacity;
                this.gl.BufferData(GLEnum.ArrayBuffer, (nuint)(this.vertexBufferCapacity * sizeof(GLVertex)), null, GLEnum.DynamicDraw);
                this.vertexBufferOffset = 0;
                this.vertexBufferNeedsOrphan = false;
            }
            else if (this.vertexBufferNeedsOrphan || count > this.vertexBufferCapacity - this.vertexBufferOffset)
            {
                this.gl.BufferData(GLEnum.ArrayBuffer, (nuint)(this.vertexBufferCapacity * sizeof(GLVertex)), null, GLEnum.DynamicDraw);
                this.vertexBufferOffset = 0;
                this.vertexBufferNeedsOrphan = false;
            }

            int firstVertex = this.vertexBufferOffset;
            fixed (GLVertex* ptr = this.vertices)
            {
                this.gl.BufferSubData(GLEnum.ArrayBuffer, (nint)(firstVertex * sizeof(GLVertex)), (nuint)(count * sizeof(GLVertex)), ptr);
            }

            this.vertexBufferOffset += count;
            return firstVertex;
        }

        public int MaxColorTargets { get; private set; } = 1;
        private Image[] effectTextures = [];
        private void BindCurrentFramebuffer()
        {
            if (this.currentContext.IsScreen)
            {
                BindFramebuffer(DefaultFramebuffer);
                SetViewport(BackBufferWidth, BackBufferHeight);
                UpdateVertexProjection();
                return;
            }

            OpenGLTexture texture = GetTexture(this.currentContext.Image);
            if (!texture.IsRenderTarget || texture.FramebufferId == 0)
            {
                throw new ArgumentException("Current OpenGL render context is not a render target.");
            }

            BindFramebuffer(texture.DrawFramebuffer);
            if (texture.AttachmentCount > 1 || currentContext.TargetCount > 1)
            {
                int count = currentContext.TargetCount;
                Span<uint> targets = stackalloc uint[count];
                targets[0] = (uint)GLEnum.ColorAttachment0;
                for (int slot = 1; slot < Math.Max(count, texture.AttachmentCount); slot++)
                {
                    uint attachment = (uint)GLEnum.ColorAttachment0 + (uint)slot;
                    uint id = 0;
                    if (slot < count)
                    {
                        var extra = GetTexture(currentContext.GetTarget(slot));
                        if (extra.Owner != this || extra.IsDisposed || !extra.IsRenderTarget)
                            throw new ArgumentException("Expected a live render attachment from this device.");
                        id = extra.TextureId;
                        targets[slot] = attachment;
                    }
                    this.gl.FramebufferTexture2D(GLEnum.Framebuffer, (GLEnum)attachment, GLEnum.Texture2D, id, 0);
                }
                this.gl.DrawBuffers(targets, isOpenGLES && RenderEffectApiVersion < 300);
                texture.AttachmentCount = count;
            }
            SetViewport(texture.Width, texture.Height);
            UpdateVertexProjection();
        }

        private void SetScissorState(bool enabled, Rect rect)
        {
            this.currentScissorEnabled = enabled;
            this.currentScissorRect = enabled ? rect : default;
        }

        private void ApplyScissor(bool enabled, Rect rect)
        {
            if (!enabled)
            {
                if (this.appliedScissorEnabled != false)
                {
                    this.gl.Disable(EnableCap.ScissorTest);
                    this.appliedScissorEnabled = false;
                    this.appliedScissorRect = default;
                    this.appliedScissorTargetHeight = -1;
                }

                return;
            }

            int targetHeight = GetCurrentTargetHeight() + (IsScreenTarget ? this.screenFramebufferOffsetY : 0);
            if (this.appliedScissorEnabled != true)
            {
                this.gl.Enable(EnableCap.ScissorTest);
                this.appliedScissorEnabled = true;
            }

            if (this.appliedScissorRect == rect && this.appliedScissorTargetHeight == targetHeight)
            {
                return;
            }

            this.gl.Scissor(rect.X, Math.Max(0, targetHeight - rect.Y - rect.Height), (uint)Math.Max(0, rect.Width), (uint)Math.Max(0, rect.Height));
            this.appliedScissorRect = rect;
            this.appliedScissorTargetHeight = targetHeight;
        }

        private void UseProgram(uint value)
        {
            if (this.appliedProgram == value)
            {
                return;
            }

            this.gl.UseProgram(value);
            this.appliedProgram = value;
        }

        private void BindArrayBuffer(uint value)
        {
            if (this.appliedArrayBuffer == value)
            {
                return;
            }

            this.gl.BindBuffer(GLEnum.ArrayBuffer, value);
            this.appliedArrayBuffer = value;
        }

        private void BindElementArrayBuffer(uint value)
        {
            if (this.appliedElementArrayBuffer == value)
            {
                return;
            }

            this.gl.BindBuffer(GLEnum.ElementArrayBuffer, value);
            this.appliedElementArrayBuffer = value;
        }

        private void BindTexture2D(uint value)
        {
            if (this.appliedTexture2D == value)
            {
                return;
            }

            this.gl.BindTexture(GLEnum.Texture2D, value);
            this.appliedTexture2D = value;
        }

        private void BindFramebuffer(uint value)
        {
            if (this.appliedFramebuffer == value)
            {
                return;
            }

            this.gl.BindFramebuffer(GLEnum.Framebuffer, value);
            this.appliedFramebuffer = value;
        }

        private void SetViewport(int width, int height)
        {
            width = Math.Max(1, width);
            height = Math.Max(1, height);
            int y = IsScreenTarget ? this.screenFramebufferOffsetY : 0;
            if (this.appliedViewportWidth == width && this.appliedViewportHeight == height && this.appliedViewportY == y)
            {
                return;
            }

            this.gl.Viewport(0, y, (uint)width, (uint)height);
            this.appliedViewportWidth = width;
            this.appliedViewportHeight = height;
            this.appliedViewportY = y;
        }

        private void ConfigureVertexLayout()
        {
            BindArrayBuffer(this.vertexBuffer);
            this.gl.BufferData(GLEnum.ArrayBuffer, (nuint)(this.vertexBufferCapacity * sizeof(GLVertex)), null, GLEnum.DynamicDraw);
            this.vertexBufferOffset = 0;
            this.vertexBufferNeedsOrphan = false;
            this.gl.EnableVertexAttribArray(0);
            this.gl.EnableVertexAttribArray(1);
            this.gl.EnableVertexAttribArray(2);
            this.appliedVertexLayoutBase = -1;
            ApplyVertexLayout(0);
        }

        private void ApplyVertexLayout(int baseVertex)
        {
            if (this.appliedVertexLayoutBase == baseVertex)
            {
                return;
            }

            BindArrayBuffer(this.vertexBuffer);
            uint stride = (uint)sizeof(GLVertex);
            nint baseOffset = baseVertex * sizeof(GLVertex);
            this.gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, stride, (void*)baseOffset);
            this.gl.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, stride, (void*)(baseOffset + (2 * sizeof(float))));
            this.gl.VertexAttribPointer(2, 4, VertexAttribPointerType.UnsignedByte, true, stride, (void*)(baseOffset + (4 * sizeof(float))));
            this.appliedVertexLayoutBase = baseVertex;
        }

        private void UpdateVertexProjection()
        {
            int targetWidth = GetCurrentTargetWidth();
            int targetHeight = GetCurrentTargetHeight();
            float coordinateScaleX = 1.0f;
            float coordinateScaleY = 1.0f;
            float translationX = 0.0f;
            float translationY = 0.0f;
            if (Context?.GetTargetScales(this.currentContext) is { } scales)
            {
                coordinateScaleX = scales.ScaleRatioX;
                coordinateScaleY = scales.ScaleRatioY;
                translationX = scales.TranslationX;
                translationY = scales.TranslationY;
            }

            this.vertexProjectionScaleX = 2.0f * coordinateScaleX / targetWidth;
            this.vertexProjectionScaleY = -2.0f * coordinateScaleY / targetHeight;
            this.vertexProjectionOffsetX = 2.0f * translationX / targetWidth - 1.0f;
            this.vertexProjectionOffsetY = 1.0f - 2.0f * translationY / targetHeight;
        }

        private int GetCurrentTargetWidth()
        {
            if (this.currentContext.IsScreen)
            {
                return Math.Max(1, BackBufferWidth);
            }

            return Math.Max(1, this.currentContext.Image?.Width ?? BackBufferWidth);
        }

        private int GetCurrentTargetHeight()
        {
            if (this.currentContext.IsScreen)
            {
                return Math.Max(1, BackBufferHeight);
            }

            return Math.Max(1, this.currentContext.Image?.Height ?? BackBufferHeight);
        }

        private Transform2D? GetCurrentTransform()
        {
            // 离屏图集使用自身坐标，屏幕相机变换只在贴回屏幕时应用。
            if (Context.GetTargetScales(this.currentContext) == null)
            {
                return null;
            }

            return Context.TransformStack.Count > 0 ? Context.TransformStack.Peek() : null;
        }

        private static VertexColor ToVertexColor(Color color, bool additive)
        {
            int alpha = Math.Clamp(color.Alpha, 0, 255);
            int red = Math.Clamp(color.Red, 0, 255);
            int green = Math.Clamp(color.Green, 0, 255);
            int blue = Math.Clamp(color.Blue, 0, 255);
            if (alpha != 255)
            {
                red = (red * alpha + 127) / 255;
                green = (green * alpha + 127) / 255;
                blue = (blue * alpha + 127) / 255;
            }

            return new VertexColor((byte)red, (byte)green, (byte)blue, additive ? (byte)0 : (byte)alpha);
        }

        private static VertexColor ToPackedVertexColor(uint packedColor, bool additive)
        {
            int alpha = (byte)(packedColor >> 24);
            int red = (byte)(packedColor >> 16);
            int green = (byte)(packedColor >> 8);
            int blue = (byte)packedColor;
            if (alpha != 255)
            {
                red = (red * alpha + 127) / 255;
                green = (green * alpha + 127) / 255;
                blue = (blue * alpha + 127) / 255;
            }

            return new VertexColor((byte)red, (byte)green, (byte)blue, additive ? (byte)0 : (byte)alpha);
        }

        private static float ToFloat(int value)
        {
            return Math.Clamp(value, 0, 255) / 255f;
        }

        private static byte[] ConvertPackedAbgrToRgba(ReadOnlySpan<int> data, int width, int height)
        {
            int pixelCount = checked(width * height);
            byte[] rgba = new byte[checked(pixelCount * 4)];
            int count = Math.Min(pixelCount, data.Length);
            for (int i = 0, dst = 0; i < count; i++, dst += 4)
            {
                uint value = unchecked((uint)data[i]);
                rgba[dst] = (byte)(value & 0xFF);
                rgba[dst + 1] = (byte)((value >> 8) & 0xFF);
                rgba[dst + 2] = (byte)((value >> 16) & 0xFF);
                rgba[dst + 3] = (byte)(value >> 24);
            }

            return rgba;
        }

        private static byte[] ConvertPackedArgbToRgba(ReadOnlySpan<int> data, int width, int height)
        {
            int pixelCount = checked(width * height);
            byte[] rgba = new byte[checked(pixelCount * 4)];
            int count = Math.Min(pixelCount, data.Length);
            for (int i = 0, dst = 0; i < count; i++, dst += 4)
            {
                uint value = unchecked((uint)data[i]);
                rgba[dst] = (byte)((value >> 16) & 0xFF);
                rgba[dst + 1] = (byte)((value >> 8) & 0xFF);
                rgba[dst + 2] = (byte)(value & 0xFF);
                rgba[dst + 3] = (byte)(value >> 24);
            }

            return rgba;
        }

        private static int[] ConvertRgbaToPackedArgb(ReadOnlySpan<byte> rgba, int width, int height)
        {
            int pixelCount = checked(width * height);
            int[] data = new int[pixelCount];
            int count = Math.Min(pixelCount, rgba.Length / 4);
            for (int i = 0, src = 0; i < count; i++, src += 4)
            {
                data[i] = (rgba[src + 3] << 24) | (rgba[src] << 16) | (rgba[src + 1] << 8) | rgba[src + 2];
            }

            return data;
        }




        private static byte Expand4(int value)
        {
            return (byte)((value << 4) | value);
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            this.computeDevice?.DisposeResources();
            DisposeMeshes();
            this.whitePixel?.Dispose();
            if (this.vertexArray != 0)
            {
                this.gl.DeleteVertexArray(this.vertexArray);
                this.vertexArray = 0;
            }

            if (this.vertexBuffer != 0)
            {
                this.gl.DeleteBuffer(this.vertexBuffer);
                this.vertexBuffer = 0;
            }

            if (this.quadIndexBuffer != 0)
            {
                this.gl.DeleteBuffer(this.quadIndexBuffer);
                this.quadIndexBuffer = 0;
            }

            if (this.renderEffectConstantBuffer != 0)
            {
                this.gl.DeleteBuffer(this.renderEffectConstantBuffer);
                this.renderEffectConstantBuffer = 0;
            }

            if (this.program != 0)
            {
                this.gl.DeleteProgram(this.program);
                this.program = 0;
            }

            foreach (uint effectProgram in this.renderEffectPrograms.Values)
            {
                this.gl.DeleteProgram(effectProgram);
            }

            this.renderEffectPrograms.Clear();
            this.renderEffectUniforms.Clear();
        }

        private sealed record RenderEffectUniform(int Location, WindFxParameterType Type, int Offset)
        {
            public RenderConstantCache Cache { get; } = new();
            public int ComponentCount => Type switch
            {
                WindFxParameterType.Vector2 => 2,
                WindFxParameterType.Vector3 => 3,
                WindFxParameterType.Vector4 => 4,
                WindFxParameterType.Matrix4x4 => 16,
                _ => 1
            };
        }

        private struct PendingDrawCommand
        {
            public Image[] EffectTextures;
            public RenderEffectPass RenderEffectPass;
            public uint RenderEffectProgram;
            public int RenderEffectParameterSnapshotIndex;
            public int FirstVertex;
            public int VertexCount;
            public OpenGLPrimitiveType PrimitiveType;
            public OpenGLTexture Texture;
            public int DrawMode;
            public bool ScissorEnabled;
            public Rect ScissorRect;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private readonly struct GLVertex
        {
            public readonly float X;
            public readonly float Y;
            public readonly float U;
            public readonly float V;
            public readonly byte R;
            public readonly byte G;
            public readonly byte B;
            public readonly byte A;
            public GLVertex(float x, float y, float u, float v, byte r, byte g, byte b, byte a)
            {
                this.X = x;
                this.Y = y;
                this.U = u;
                this.V = v;
                this.R = r;
                this.G = g;
                this.B = b;
                this.A = a;
            }
        }

        private readonly record struct VertexColor(byte R, byte G, byte B, byte A);
        private readonly record struct TextureUploadFormat(uint SourceFormat, string Name, InternalFormat InternalFormat, GlPixelFormat Format, PixelType Type, int BytesPerPixel, bool IsCompressed);
        private readonly record struct TextureRegion(float OffsetX, float OffsetY, float ScaleX, float ScaleY, float TexelX, float TexelY, float FlipY);
        internal sealed class OpenGLTexture : IDisposable
        {
            private readonly OpenGLGraphicsDriver driver;
            public OpenGLTexture(OpenGLGraphicsDriver driver, uint textureId, uint framebufferId, int width, int height, bool isRenderTarget)
            {
                this.driver = driver;
                TextureId = textureId;
                FramebufferId = framebufferId;
                Width = width;
                Height = height;
                IsRenderTarget = isRenderTarget;
            }

            public uint TextureId { get; private set; }
            public uint FramebufferId { get; private set; }
            public uint MultisampleFramebuffer { get; set; }
            public uint MultisampleColor { get; set; }
            public uint DrawFramebuffer => MultisampleFramebuffer != 0 ? MultisampleFramebuffer : FramebufferId;
            internal int AttachmentCount { get; set; } = 1;
            public uint DepthBufferId { get; set; }
            public OpenGLGraphicsDriver Owner => this.driver;
            public int MinFilter { get; set; } = (int)GLEnum.Linear;
            public int Width { get; }
            public int Height { get; }
            public bool IsRenderTarget { get; }
            public bool IsStorage { get; init; }
            public bool IsDisposed => TextureId == 0;

            public void Dispose()
            {
                if (IsDisposed)
                {
                    return;
                }

                this.driver.DeleteTexture(this);
                TextureId = 0;
                FramebufferId = 0;
            }
        }

        internal sealed class OpenGLDeviceImage : DeviceImage
        {
            private readonly OpenGLGraphicsDriver driver;
            private readonly bool ownsTexture;
            internal bool OwnsTexture => ownsTexture;
            public OpenGLDeviceImage(OpenGLGraphicsDriver driver, OpenGLTexture texture, bool ownsTexture, int s, int t, int width, int height) : base(width, height)
            {
                this.driver = driver ?? throw new ArgumentNullException(nameof(driver));
                Texture = texture ?? throw new ArgumentNullException(nameof(texture));
                this.ownsTexture = ownsTexture;
                this.GraphicsDriver = driver;
                if (texture.MultisampleFramebuffer != 0)
                    this.ActualSampleCount = this.RequestedSampleCount = IMultisampleRenderTargetDriver.SampleCount;
                SetNativeData(texture, !ownsTexture);
                this.S = s;
                this.T = t;
                this.Width = width;
                this.Height = height;
                this.ActualWidth = texture.Width;
                this.ActualHeight = texture.Height;
                this.MaxS = Math.Min(texture.Width, s + width);
                this.MaxT = Math.Min(texture.Height, t + height);
            }

            public OpenGLTexture Texture { get; private set; }
            public override bool IsDisposed => Texture == null || Texture.IsDisposed;
            public override int TextureWidth => Texture?.Width ?? this.ActualWidth;
            public override int TextureHeight => Texture?.Height ?? this.ActualHeight;

            public override Image GetRenderSource()
            {
                return this;
            }

            protected override bool EnsureBitsForLock()
            {
                if (this.Bits != null)
                {
                    return true;
                }

                if (Texture == null || Texture.IsDisposed)
                {
                    return base.EnsureBitsForLock();
                }

                byte[] rgba = this.driver.ReadTextureData(Texture);
                this.Bits = ConvertRgbaToPackedArgb(rgba, Texture.Width, Texture.Height);
                this.ActualWidth = Texture.Width;
                this.ActualHeight = Texture.Height;
                this.HasAlpha = false;
                this.HasTrans = false;
                foreach (int pixel in this.Bits)
                {
                    if (((uint)pixel >> 24) < 255)
                    {
                        this.HasAlpha = true;
                        this.HasTrans = true;
                        break;
                    }
                }

                return true;
            }

            public override void Unlock()
            {
                bool uploadNativeData = this.LockCount == 1 && this.Bits != null && Texture != null && !Texture.IsDisposed;
                base.Unlock();
                if (!uploadNativeData)
                {
                    return;
                }

                byte[] rgba = ConvertPackedArgbToRgba(this.Bits, Texture.Width, Texture.Height);
                this.driver.UploadTextureData(Texture, 0, 0, Texture.Width, Texture.Height, rgba);
                SetNativeData(Texture, this.NativeDataExplicit);
            }

            public override void FillRect(Rect rect, Color color, int drawMode)
            {
                this.driver.RenderDevice.FillRect(rect, color, drawMode);
            }

            public override void ClearRect(Rect rect)
            {
                this.driver.RenderDevice.ClearRect(rect);
            }

            public override void Blt(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
            {
                this.driver.RenderDevice.Blt(image, x, y, srcRect, color, drawMode);
            }

            public override void BltF(Image image, float x, float y, Rect srcRect, Rect clipRect, Color color, int drawMode)
            {
                this.driver.RenderDevice.BltF(image, x, y, srcRect, clipRect, color, drawMode);
            }

            public override void BltRotated(Image image, float x, float y, Rect srcRect, Rect clipRect, Color color, int drawMode, double rot, float rotCenterX, float rotCenterY)
            {
                this.driver.RenderDevice.BltRotated(image, x, y, srcRect, clipRect, color, drawMode, rot, rotCenterX, rotCenterY);
            }

            public override void StretchBlt(Image image, Rect destRect, Rect srcRect, Rect clipRect, Color color, int drawMode, bool fastStretch)
            {
                this.driver.RenderDevice.BltStretched(image, destRect, srcRect, clipRect, color, drawMode, fastStretch, false);
            }

            public override void BltMirror(Image image, int x, int y, Rect srcRect, Color color, int drawMode)
            {
                this.driver.RenderDevice.BltMirror(image, x, y, srcRect, color, drawMode);
            }

            public override void StretchBltMirror(Image image, Rect destRect, Rect srcRect, Rect clipRect, Color color, int drawMode, bool fastStretch)
            {
                this.driver.RenderDevice.BltStretched(image, destRect, srcRect, clipRect, color, drawMode, fastStretch, true);
            }

            public override void BltMatrix(Image image, float x, float y, ref Transform2D matrix, Rect clipRect, Color color, int drawMode, Rect srcRect, bool blend)
            {
                this.driver.RenderDevice.BltMatrix(image, x, y, ref matrix, clipRect, color, drawMode, srcRect, blend);
            }

            public override void BltTrianglesTex(Image texture, Span<InlineArray3<TriVertex>> vertices, int numTriangles, Rect clipRect, Color color, int drawMode, float tx, float ty, bool blend)
            {
                this.driver.RenderDevice.BltTriangles(texture, vertices, numTriangles, clipRect, color, drawMode, tx, ty, blend);
            }

            public override void Dispose()
            {
                if (this.ownsTexture)
                {
                    Texture?.Dispose();
                }

                Texture = null;
                SetNativeData(null, this.NativeDataExplicit);
                base.Dispose();
            }
        }
    }
}
