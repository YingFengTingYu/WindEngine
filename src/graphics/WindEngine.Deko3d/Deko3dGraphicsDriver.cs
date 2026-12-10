using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;

namespace WindEngine
{
    internal enum Deko3dPrimitiveType
    {
        IndexedQuads,
        Triangles,
        Lines
    }

    [Flags]
    internal enum Deko3dBatchEffects
    {
        None = 0,
        MirrorVertically = 1,
        MirrorHorizontally = 2
    }

    public unsafe sealed partial class Deko3dGraphicsDriver : IGraphicsDriver, Assets.IAssetTextureDriver, IMultisampleRenderTargetDriver
    {
        public int MaxColorTargets => 8;
        public RenderContext Context => RenderDevice.Context;

        private const int MaxVertices = 16384;
        private const int MaxQuadIndexVertices = 65532;
        private readonly IGraphicsDriverHost host;
        private Deko3dVertex[] vertices = new Deko3dVertex[MaxVertices];
        private PendingDrawCommand[] pendingDrawCommands = new PendingDrawCommand[1024];
        private RenderEffectParameterSnapshot[] renderEffectParameterSnapshots = new RenderEffectParameterSnapshot[16];
        private readonly Dictionary<RenderEffectPass, nint> renderEffectPrograms = new();
        private readonly Dictionary<WindFxPass, IReadOnlyList<WindFxParameter>> renderEffectDefinitions = new();
        private readonly Dictionary<RenderEffectPass, Deko3dParameterLayout> renderEffectLayouts = new();
        private readonly HashSet<Deko3dTexture> textures = new();
        private int vertexCount, batchStartVertex, pendingDrawCommandCount, renderEffectParameterSnapshotCount;
        private Deko3dTexture currentTexture;
        private Deko3dPrimitiveType currentPrimitiveType = Deko3dPrimitiveType.Triangles;
        private int currentDrawMode;
        private bool currentAdditive, currentScissorEnabled;
        private Rect currentScissorRect;
        private float currentOffsetX, currentOffsetY;
        private float vertexProjectionScaleX, vertexProjectionScaleY, vertexProjectionOffsetX, vertexProjectionOffsetY;
        private Transform2D? currentTransform;
        private ulong currentTransformStackVersion;
        private bool cachedBatchClipValid;
        private Rect cachedBatchClipSource, cachedBatchDeviceClip;
        private Image cachedBatchClipTarget;
        private HRenderContext currentContext = HRenderContext.Screen;
        private RenderEffectPass activeRenderEffectPass;
        private Image[] effectTextures = [];
        private RenderEffectParameterSnapshot activeRenderEffectParameters;
        private HRenderContext activeRenderEffectContext;
        private nint activeRenderEffectProgram;
        private Deko3dDeviceImage whitePixel;
        private bool disposed;
        public Deko3dGraphicsDriver(IGraphicsDriverHost host)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            if (Deko3dNative.Initialize() == 0)
            {
                Deko3dNative.Shutdown();
                throw new InvalidOperationException("deko3d initialization failed; see native.log.");
            }

            try
            {
                RenderDevice = new Deko3dRenderDevice(this);
                this.computeDevice = new DekoComputeDevice(this);
            }
            catch
            {
                Deko3dNative.Shutdown();
                throw;
            }
        }

        public RenderDevice RenderDevice { get; }
        public object NativeSpriteBatch => null;
        public object NativeGraphicsDevice => this;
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
        private bool IsScreenTarget => this.currentContext.IsScreen;

        public void Present()
        {
            SubmitPendingDraws();
        }

        internal void InvokeOnRenderThread(Action action)
        {
            this.host.InvokeOnRenderThread(action);
        }

        internal T InvokeOnRenderThread<T>(Func<T> action)
        {
            return this.host.InvokeOnRenderThread(action);
        }

        public void OnDrawableSizeChanged()
        {
            if (IsScreenTarget)
            {
                SubmitPendingDraws();
                BindCurrentFramebuffer();
                UpdateVertexProjection();
            }
        }

        public DeviceImage CreateImage(int width, int height)
        {
            Deko3dTexture texture = CreateNativeTexture(width, height, false);
            return new Deko3dDeviceImage(this, texture, true, 0, 0, width, height);
        }

        public DeviceImage CreateImage(ReadOnlySpan<ushort> pixels, int width, int height, PixelFormat format)
        {
            byte[] rgba = Assets.AssetTextureUpload.ExpandPackedPixels(pixels, width, height, format);
            Deko3dDeviceImage image = (Deko3dDeviceImage)CreateImage(width, height);
            try
            {
                UploadTextureData(image.Texture, 0, 0, width, height, rgba);
                return image;
            }
            catch { image.Dispose(); throw; }
        }

        public DeviceImage CreateRenderTarget(int width, int height)
        {
            Deko3dTexture texture = CreateNativeTexture(width, height, true);
            return new Deko3dDeviceImage(this, texture, true, 0, 0, width, height);
        }

        DeviceImage IMultisampleRenderTargetDriver.TryCreateMultisampleRenderTarget(int width, int height) =>
            this.host.IsRenderThread ? TryCreateMultisampleRenderTarget(width, height)
                : InvokeOnRenderThread(() => TryCreateMultisampleRenderTarget(width, height));

        private DeviceImage TryCreateMultisampleRenderTarget(int width, int height)
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            nint handle = Deko3dNative.CreateTexture(width, height, 0, 2, 1);
            if (handle == 0) return null;
            var texture = new Deko3dTexture(this, handle, width, height, true) { HasMultisample = true };
            this.textures.Add(texture);
            try { return new Deko3dDeviceImage(this, texture, true, 0, 0, width, height); }
            catch { texture.Dispose(); throw; }
        }

        public Image CreateImage(Image parent, int s, int t, int width, int height)
        {
            return new Image(parent, s, t, width, height);
        }

        public DeviceImage CreateImageFromNativeTexture(object nativeTexture, int s, int t, int width, int height)
        {
            if (nativeTexture is not Deko3dTexture texture)
            {
                throw new ArgumentException("Expected an Deko3d texture.", nameof(nativeTexture));
            }

            return new Deko3dDeviceImage(this, texture, false, s, t, width, height);
        }

        public DeviceImage CreateImageFromNativeRenderTarget(object nativeRenderTarget)
        {
            if (nativeRenderTarget is not Deko3dTexture texture || !texture.IsRenderTarget)
            {
                throw new ArgumentException("Expected an Deko3d render target texture.", nameof(nativeRenderTarget));
            }

            return new Deko3dDeviceImage(this, texture, false, 0, 0, texture.Width, texture.Height);
        }

        public DeviceImage CreateImageCopy(Image image)
        {
            if (Assets.AssetImage.TryCopy(this, image, out var assetCopy)) return assetCopy;
            Deko3dTexture source = GetTexture(image);
            Deko3dDeviceImage copy = (Deko3dDeviceImage)CreateImage(source.Width, source.Height);
            int[] data = new int[source.Width * source.Height];
            GetImageData(image, data);
            SetImageData(copy, data);
            return copy;
        }

        public void GetImageData(Image image, int[] data)
        {
            if (Assets.AssetImage.Read(this, image, data)) return;
            Deko3dTexture texture = GetTexture(image);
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
            Deko3dTexture texture = GetTexture(image);
            byte[] rgba = ConvertPackedAbgrToRgba(data, texture.Width, texture.Height);
            UploadTextureData(texture, 0, 0, texture.Width, texture.Height, rgba);
        }

        public void SetImageData(Image image, Rect? destination, Array data)
        {
            if (Assets.AssetImage.Write(this, image, destination, data)) return;
            Deko3dTexture texture = GetTexture(image);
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
            if (!this.currentContext.IsScreen && GetTexture(this.currentContext.Image).HasMultisample)
            {
                SubmitPendingDraws();
                Deko3dNative.ResolveTarget();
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

        public bool ConsumesUploadBeforeReturn => true;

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

        private static RawTextureFormat AssetFormat(string encoding) => encoding switch
        {
            "rgba8888" => RawTextureFormat.Rgba8888, "bgra8888" => RawTextureFormat.Bgra8888,
            "rgba4444" => RawTextureFormat.Rgba4444, "rgb565" => RawTextureFormat.Rgb565,
            "bc1" => RawTextureFormat.RgbaBc1, "bc3" => RawTextureFormat.RgbaBc3, "bc7" => RawTextureFormat.RgbaBc7,
            "etc1" => RawTextureFormat.RgbEtc1, "etc2-rgba" => RawTextureFormat.RgbaEtc2Eac,
            "astc4x4" => RawTextureFormat.RgbaAstc4x4, "astc6x6" => RawTextureFormat.RgbaAstc6x6,
            "rgba5551" => RawTextureFormat.Rgba5551,
            "etc2-rgb" => RawTextureFormat.RgbEtc2,
            "bc2" => RawTextureFormat.RgbaBc2,
            "astc5x5" => RawTextureFormat.RgbaAstc5x5,
            "astc8x8" => RawTextureFormat.RgbaAstc8x8,
            "etc2-rgba1" => RawTextureFormat.RgbA1Etc2,
            "bc6h-ufloat" => RawTextureFormat.Bc6HUFloat,
            "bc6h-sfloat" => RawTextureFormat.Bc6HSFloat,
            "astc5x4" => RawTextureFormat.RgbaAstc5x4,
            "astc6x5" => RawTextureFormat.RgbaAstc6x5,
            "astc8x5" => RawTextureFormat.RgbaAstc8x5,
            "astc8x6" => RawTextureFormat.RgbaAstc8x6,
            "astc10x5" => RawTextureFormat.RgbaAstc10x5,
            "astc10x6" => RawTextureFormat.RgbaAstc10x6,
            "astc10x8" => RawTextureFormat.RgbaAstc10x8,
            "astc10x10" => RawTextureFormat.RgbaAstc10x10,
            "astc12x10" => RawTextureFormat.RgbaAstc12x10,
            "astc12x12" => RawTextureFormat.RgbaAstc12x12,
            _ => (RawTextureFormat)uint.MaxValue
        };

        public bool SupportsAssetTexture(string encoding, IReadOnlyList<Assets.AssetMip> mips)
            => mips.Count != 0 && Deko3dNative.SupportsTextureFormat((uint)AssetFormat(encoding)) != 0;

        public DeviceImage CreateAssetTexture(string encoding, IReadOnlyList<Assets.AssetMip> mips, ReadOnlyMemory<byte> data)
        {
            if (!host.IsRenderThread) return InvokeOnRenderThread(() => CreateAssetTexture(encoding, mips, data));
            var first = mips[0];
            uint format = (uint)AssetFormat(encoding);
            var texture = CreateTexture(first.Width, first.Height, false, format, mips.Count);
            try
            {
                for (int i = 0; i < mips.Count; i++)
                {
                    var mip = mips[i];
                    UploadRawTextureData(texture, 0, 0, mip.Width, mip.Height, data.Span.Slice((int)mip.Offset, mip.Length), format, (uint)mip.RowPitch, i);
                }
                return new Deko3dDeviceImage(this, texture, true, 0, 0, first.Width, first.Height);
            }
            catch { texture.Dispose(); throw; }
        }

        internal Deko3dTexture CreateNativeTexture(int width, int height, bool renderTarget) => CreateTexture(width, height, renderTarget, 0);
        private Deko3dTexture CreateTexture(int width, int height, bool renderTarget, uint format, int levels = 1)
        {
            if (!this.host.IsRenderThread)
            {
                return InvokeOnRenderThread(() => CreateTexture(width, height, renderTarget, format, levels));
            }

            ObjectDisposedException.ThrowIf(this.disposed, this);
            if (width <= 0 || height <= 0 || width > 16384 || height > 16384)
            {
                throw new ArgumentOutOfRangeException(nameof(width));
            }

            if (Deko3dNative.SupportsTextureFormat(format) == 0)
            {
                string name = RawTextureFormats.TryGetInfo(format, out RawTextureFormatInfo info) ? info.Name : "Unknown";
                throw new NotSupportedException($"deko3d does not support native raw texture format {name} ({format}).");
            }

            nint handle = Deko3dNative.CreateTexture(width, height, format, renderTarget ? 1 : 0, levels);
            if (handle == 0)
            {
                throw new InvalidOperationException($"deko3d texture creation failed: {width}x{height}, format={format}.");
            }

            Deko3dTexture texture = new(this, handle, width, height, renderTarget);
            this.textures.Add(texture);
            return texture;
        }

        internal bool UploadTextureData(Deko3dTexture texture, int x, int y, int width, int height, ReadOnlySpan<byte> data) => UploadRawTextureData(texture, x, y, width, height, data, 0);
        internal bool UploadRawTextureData(Deko3dTexture texture, int x, int y, int width, int height, ReadOnlySpan<byte> data, uint format, uint rowPitch = 0, int level = 0)
        {
            if (texture.HasMultisample)
                throw new NotSupportedException("Draw into a multisampled scene target to change its pixels.");
            if (!this.host.IsRenderThread)
            {
                byte[] copy = data.ToArray();
                return InvokeOnRenderThread(() => UploadRawTextureData(texture, x, y, width, height, copy, format, rowPitch, level));
            }

            SubmitPendingDraws();
            fixed (byte* ptr = data)
            {
                if (Deko3dNative.UploadTexture(texture.TextureId, x, y, width, height, ptr, data.Length, format, rowPitch, level) == 0)
                {
                    throw new InvalidOperationException($"deko3d texture upload failed: format={format}, rect={x},{y},{width},{height}, bytes={data.Length}, pitch={rowPitch}.");
                }
            }

            return true;
        }

        internal byte[] ReadTextureData(Deko3dTexture texture)
        {
            if (!this.host.IsRenderThread)
            {
                return InvokeOnRenderThread(() => ReadTextureData(texture));
            }

            SubmitPendingDraws();
            byte[] data = new byte[checked(texture.Width * texture.Height * 4)];
            fixed (byte* ptr = data)
            {
                if (Deko3dNative.ReadTexture(texture.TextureId, ptr, data.Length) == 0)
                {
                    throw new InvalidOperationException("deko3d texture readback failed.");
                }
            }

            return data;
        }

        internal void SetCurrentContext(HRenderContext context)
        {
            if (this.currentContext == context)
            {
                return;
            }

            SubmitPendingDraws();
            this.currentContext = context;
            this.currentTransform = GetCurrentTransform();
            this.currentTransformStackVersion = Context.TransformStackVersion;
            this.cachedBatchClipValid = false;
            BindCurrentFramebuffer();
        }

        internal void Clear(Color color)
        {
            SubmitPendingDraws();
            ApplyScissor(this.currentScissorEnabled, this.currentScissorRect);
            Deko3dNative.Clear(ToFloat(color.Red), ToFloat(color.Green), ToFloat(color.Blue), ToFloat(color.Alpha));
        }

        internal void ClearRect(Rect rect)
        {
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            rect = Context.MapOutputClearRect(this.currentContext, rect);

            SubmitPendingDraws();
            bool oldScissor = this.currentScissorEnabled;
            Rect oldRect = this.currentScissorRect;
            ApplyScissor(true, rect);
            Deko3dNative.Clear(0f, 0f, 0f, 0f);
            ApplyScissor(oldScissor, oldRect);
        }

        internal bool ConfigureBatch(Deko3dPrimitiveType primitiveType, Image textureImage, int drawMode, Rect? clipRect, float offsetX, float offsetY)
        {
            Deko3dTexture texture = textureImage == null ? null : GetTexture(textureImage);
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
                    scissorRect = Deko3dRenderDevice.GetDeviceClipRect(Context, sourceClip, this.currentContext, this.currentTransform);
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
            if (primitiveType == Deko3dPrimitiveType.IndexedQuads && this.batchStartVertex == this.vertexCount)
            {
                AlignQuadBatchStart();
            }

            return !scissorEnabled || !scissorRect.IsEmpty();
        }

        internal void AddQuad(Image image, FRect destination, Rect source, Color color, bool extraOffset, bool sourceOffsetsUsed, Deko3dBatchEffects effects, bool additive, Transform2D? localTransform = null, Vector2 center = default)
        {
            if (image == null || source.Width <= 0 || source.Height <= 0 || destination.Width == 0.0 || destination.Height == 0.0)
            {
                return;
            }

            Deko3dTexture texture = GetTexture(image);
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

            bool mirrorX = (effects & Deko3dBatchEffects.MirrorHorizontally) != 0;
            bool mirrorY = (effects & Deko3dBatchEffects.MirrorVertically) != 0;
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
            if (this.vertexCount > MaxQuadIndexVertices - 4)
            {
                SubmitPendingDraws();
            }

            AlignQuadBatchStart();
            int baseIndex = this.vertexCount;
            EnsureVertexCapacity(4);
            AddTexturedVertex((float)destination.X, (float)destination.Y, u1, v1, vertexColor, localTransform, center);
            AddTexturedVertex((float)(destination.X + destination.Width), (float)destination.Y, u2, v1, vertexColor, localTransform, center);
            AddTexturedVertex((float)destination.X, (float)(destination.Y + destination.Height), u1, v2, vertexColor, localTransform, center);
            AddTexturedVertex((float)(destination.X + destination.Width), (float)(destination.Y + destination.Height), u2, v2, vertexColor, localTransform, center);
            if (this.vertexCount - baseIndex != 4)
            {
                throw new InvalidOperationException("Unexpected Deko3d quad vertex count.");
            }
        }

        internal void AddQuadVertices(Span<TriVertex> sourceVertices, Color? overrideColor)
        {
            if (sourceVertices.Length < 4)
            {
                return;
            }

            if (this.vertexCount > MaxQuadIndexVertices - 4)
            {
                SubmitPendingDraws();
            }

            AlignQuadBatchStart();
            EnsureVertexCapacity(4);
            bool flipY = this.currentTexture?.IsRenderTarget == true;
            VertexColor defaultColor = ToVertexColor(overrideColor ?? Color.White, this.currentAdditive);
            for (int i = 0; i < 4; i++)
            {
                TriVertex vertex = sourceVertices[i];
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

        internal Deko3dDeviceImage GetWhitePixelImage()
        {
            if (this.whitePixel != null && !this.whitePixel.IsDisposed)
            {
                return this.whitePixel;
            }

            this.whitePixel = (Deko3dDeviceImage)CreateImage(1, 1);
            // This new image cannot be referenced by earlier draws. Upload it
            // before submission, without recursively submitting the CPU batch.
            uint pixel = uint.MaxValue;
            if (Deko3dNative.UploadTexture(this.whitePixel.Texture.TextureId, 0, 0, 1, 1, &pixel, sizeof(uint), 0, 0, 0) == 0)
            {
                throw new InvalidOperationException("deko3d white texture upload failed.");
            }

            return this.whitePixel;
        }

        internal void SetRenderEffectState(RenderEffectPass pass, in RenderEffectParameterSnapshot parameters, HRenderContext context)
        {
            FlushBatch();
            this.activeRenderEffectPass = pass;
            effectTextures = pass?.TextureSlots ?? [];
            this.activeRenderEffectParameters = parameters;
            this.activeRenderEffectContext = context;
            this.activeRenderEffectProgram = 0;
            if (pass != null)
            {
                GetWhitePixelImage();
                TryGetRenderEffectProgram(pass, out this.activeRenderEffectProgram);
                if (this.activeRenderEffectProgram != 0)
                {
                    this.activeRenderEffectParameters = this.renderEffectLayouts[pass].Apply(parameters);
                }
            }
        }

        internal void RegisterRenderEffectDefinition(WindFxDocument document)
        {
            foreach (WindFxPass pass in document.Techniques.SelectMany(technique => technique.Passes))
            {
                this.renderEffectDefinitions[pass] = document.Parameters;
            }
        }

        internal static Deko3dTexture GetTexture(Image image)
        {
            if (image?.GetRenderSource() is not Deko3dDeviceImage deviceImage || deviceImage.Texture == null)
            {
                throw new ArgumentException("Expected an Deko3d device image.", nameof(image));
            }

            return deviceImage.Texture;
        }

        private static TextureRegion GetTextureRegion(Image image, Deko3dTexture texture)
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

        internal void DeleteTexture(Deko3dTexture texture)
        {
            if (!this.host.IsRenderThread)
            {
                InvokeOnRenderThread(() => DeleteTexture(texture));
                return;
            }

            SubmitPendingDraws();
            if (currentContext.ContainsNativeTarget(texture)) RenderDevice.SetCurrentContext(HRenderContext.Screen);
            Deko3dNative.DestroyTexture(texture.TextureId);
            this.textures.Remove(texture);
        }

        private bool TryGetRenderEffectProgram(RenderEffectPass pass, out nint program)
        {
            if (this.renderEffectPrograms.TryGetValue(pass, out program))
            {
                return true;
            }

            WindFxShader vs = pass.VertexShader;
            WindFxShader fs = pass.PixelShader;
            if (!string.Equals(vs?.Format, "dksh", StringComparison.OrdinalIgnoreCase) || !string.Equals(fs?.Format, "dksh", StringComparison.OrdinalIgnoreCase))
            {
                program = 0;
                return false;
            }

            Deko3dParameterLayout layout = new(this.renderEffectDefinitions[pass.Definition], vs, fs);
            fixed (byte* v = vs.Data.Span)
            fixed (byte* f = fs.Data.Span)
            {
                program = Deko3dNative.CreateProgram(v, vs.Data.Length, f, fs.Data.Length);
            }

            if (program == 0)
            {
                throw new InvalidDataException($"Invalid deko3d shader for {pass.Definition.Name}.");
            }

            this.renderEffectPrograms.Add(pass, program);
            this.renderEffectLayouts.Add(pass, layout);
            Console.WriteLine($"[LAWN-DK] windfx.pass={pass.Definition.Name} vertex.bytes={vs.Data.Length} fragment.bytes={fs.Data.Length}");
            return true;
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
            this.vertices[this.vertexCount++] = new Deko3dVertex(ndcX, ndcY, u, v, color.R, color.G, color.B, color.A);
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

            if (this.currentPrimitiveType == Deko3dPrimitiveType.IndexedQuads && (count & 3) != 0)
            {
                throw new InvalidOperationException("Deko3d indexed quad batches must contain a multiple of four vertices.");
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
                Textures = renderEffectActive ? effectTextures : null,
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

            fixed (Deko3dVertex* ptr = this.vertices)
            {
                if (Deko3dNative.UploadVertices(ptr, checked(this.vertexCount * sizeof(Deko3dVertex))) == 0)
                {
                    throw new InvalidOperationException("deko3d vertex upload failed.");
                }
            }

            int gpuFirstVertex = 0;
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
            Span<float> constants = stackalloc float[64];
            constants.Clear();
            if (command.RenderEffectPass != null)
            {
                ReadOnlySpan<float> snapshot = this.renderEffectParameterSnapshots[command.RenderEffectParameterSnapshotIndex];
                snapshot.CopyTo(constants);
            }
            else
            {
                constants[0] = command.Texture != null ? 1 : 0;
            }

            fixed (float* ptr = constants)
            {
                Deko3dTexture texture = command.Texture ?? (command.RenderEffectPass != null ? this.whitePixel.Texture : null);
                int count = command.Textures?.Length ?? 0;
                nint* samples = stackalloc nint[count];
                for (int i = 0; i < count; i++)
                {
                    var sampled = command.Textures[i] is { } image ? GetTexture(image) : i == 0 ? texture : whitePixel.Texture;
                    if (sampled == null || sampled.Owner != this || sampled.IsDisposed) throw new ArgumentException("Invalid deko3d effect texture.");
                    samples[i] = sampled.TextureId;
                }
                for (int i = 0; !currentContext.IsScreen && i < currentContext.TargetCount; i++)
                {
                    var attachment = GetTexture(currentContext.GetTarget(i));
                    if (ReferenceEquals(texture, attachment)) throw new InvalidOperationException("Cannot sample a render attachment.");
                    for (int j = 0; j < count; j++)
                        if (samples[j] == attachment.TextureId) throw new InvalidOperationException("Cannot sample a render attachment.");
                }
                Deko3dNative.DrawTextures(texture?.TextureId ?? 0, command.RenderEffectProgram, (int)command.PrimitiveType, command.FirstVertex, command.VertexCount, command.DrawMode, ptr, samples, count);
            }
        }

        private void BindCurrentFramebuffer()
        {
            if (currentContext.TargetCount == 1) Deko3dNative.SetTarget(currentContext.IsScreen ? 0 : GetTexture(currentContext.Image).TextureId);
            else
            {
                nint* attachments = stackalloc nint[currentContext.TargetCount];
                for (int i = 0; i < currentContext.TargetCount; i++)
                {
                    var image = GetTexture(currentContext.GetTarget(i));
                    if (image.Owner != this || !image.IsRenderTarget || image.IsDisposed) throw new ArgumentException("Invalid deko3d attachment.");
                    attachments[i] = image.TextureId;
                }
                Deko3dNative.SetTargets(attachments, currentContext.TargetCount);
            }
            UpdateVertexProjection();
        }

        private void SetScissorState(bool enabled, Rect rect)
        {
            this.currentScissorEnabled = enabled;
            this.currentScissorRect = enabled ? rect : default;
        }

        private void ApplyScissor(bool enabled, Rect rect)
        {
            BindCurrentFramebuffer();
            int width = GetCurrentTargetWidth(), height = GetCurrentTargetHeight();
            int left = enabled ? Math.Clamp(rect.X, 0, width) : 0;
            int top = enabled ? Math.Clamp(rect.Y, 0, height) : 0;
            int right = enabled ? Math.Clamp(rect.X + rect.Width, left, width) : width;
            int bottom = enabled ? Math.Clamp(rect.Y + rect.Height, top, height) : height;
            Deko3dNative.Scissor(left, height - bottom, right - left, bottom - top);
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

            SubmitPendingDraws();
            foreach (NativeMesh mesh in ownedMeshes) mesh.Release();
            ownedMeshes.Clear();
            foreach (Deko3dTexture texture in this.textures.ToArray())
            {
                texture.Dispose();
            }

            foreach (nint program in this.renderEffectPrograms.Values)
            {
                Deko3dNative.DestroyProgram(program);
            }

            this.renderEffectPrograms.Clear();
            this.renderEffectLayouts.Clear();
            this.renderEffectDefinitions.Clear();
            this.computeDevice?.DisposeResources();
            Deko3dNative.Shutdown();
            this.disposed = true;
        }

        private struct PendingDrawCommand
        {
            public RenderEffectPass RenderEffectPass;
            public nint RenderEffectProgram;
            public Image[] Textures;
            public int RenderEffectParameterSnapshotIndex;
            public int FirstVertex;
            public int VertexCount;
            public Deko3dPrimitiveType PrimitiveType;
            public Deko3dTexture Texture;
            public int DrawMode;
            public bool ScissorEnabled;
            public Rect ScissorRect;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private readonly struct Deko3dVertex
        {
            public readonly float X;
            public readonly float Y;
            public readonly float U;
            public readonly float V;
            public readonly byte R;
            public readonly byte G;
            public readonly byte B;
            public readonly byte A;
            public Deko3dVertex(float x, float y, float u, float v, byte r, byte g, byte b, byte a)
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
        private readonly record struct TextureRegion(float OffsetX, float OffsetY, float ScaleX, float ScaleY, float TexelX, float TexelY, float FlipY);
        internal sealed class Deko3dTexture : IDisposable
        {
            private readonly Deko3dGraphicsDriver driver;
            public Deko3dTexture(Deko3dGraphicsDriver driver, nint textureId, int width, int height, bool isRenderTarget)
            {
                this.driver = driver;
                TextureId = textureId;
                Width = width;
                Height = height;
                IsRenderTarget = isRenderTarget;
            }

            public nint TextureId { get; private set; }
            public Deko3dGraphicsDriver Owner => driver;
            public int Width { get; }
            public int Height { get; }
            public bool IsRenderTarget { get; }
            public bool IsStorage { get; init; }
            public bool HasMultisample { get; init; }
            public bool IsDisposed => TextureId == 0;

            public void Dispose()
            {
                if (IsDisposed)
                {
                    return;
                }

                this.driver.DeleteTexture(this);
                TextureId = 0;
            }
        }

        internal sealed class Deko3dDeviceImage : DeviceImage
        {
            private readonly Deko3dGraphicsDriver driver;
            private readonly bool ownsTexture;
            internal bool OwnsTexture => ownsTexture;
            public Deko3dDeviceImage(Deko3dGraphicsDriver driver, Deko3dTexture texture, bool ownsTexture, int s, int t, int width, int height) : base(width, height)
            {
                this.driver = driver ?? throw new ArgumentNullException(nameof(driver));
                Texture = texture ?? throw new ArgumentNullException(nameof(texture));
                this.ownsTexture = ownsTexture;
                this.GraphicsDriver = driver;
                if (texture.HasMultisample)
                    this.ActualSampleCount = this.RequestedSampleCount = IMultisampleRenderTargetDriver.SampleCount;
                SetNativeData(texture, !ownsTexture);
                this.S = s;
                this.T = t;
                this.Width = width;
                this.Height = height;
                this.ActualWidth = texture.Width;
                this.ActualHeight = texture.Height;
                this.MaxS = s == 0 && t == 0 ? texture.Width : Math.Min(texture.Width, s + width);
                this.MaxT = s == 0 && t == 0 ? texture.Height : Math.Min(texture.Height, t + height);
            }

            public Deko3dTexture Texture { get; private set; }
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
