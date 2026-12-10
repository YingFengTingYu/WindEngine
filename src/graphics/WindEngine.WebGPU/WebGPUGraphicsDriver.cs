using System.Runtime.CompilerServices;

namespace WindEngine
{
    public sealed partial class WebGPUGraphicsDriver : IGraphicsDriver, Assets.IAssetTextureDriver, IMultisampleRenderTargetDriver
    {
        public int MaxColorTargets => Math.Clamp(host.GetMaxColorTargets(), 1, 8);
        public RenderContext Context => RenderDevice.Context;

        private const int InitialVertexCapacity = 16384;
        private const int InitialCommandCapacity = 1024;
        private readonly IWebGPUGraphicsHost host;
        private readonly Dictionary<(ReadOnlyMemory<byte> PngBytes, MouseCursorType Type, int Size), string> cursorCache = new();
        private readonly WebGPURenderDevice renderDevice;
        private readonly Dictionary<RenderEffectPass, int> renderEffectPrograms = new();
        private WebGPUVertex[] vertices = new WebGPUVertex[InitialVertexCapacity];
        private WebGPUDrawCommand[] drawCommands = new WebGPUDrawCommand[InitialCommandCapacity];
        private int vertexCount;
        private int drawCommandCount;
        private int batchStartVertex;
        private bool batchConfigured;
        private WebGPUTarget batchTarget;
        private int batchTextureId;
        private int batchDrawMode;
        private WebGPUPrimitiveType batchPrimitiveType;
        private WebGPUShaderType batchShaderType;
        private Rect batchClip;
        private RenderEffectParameterSnapshot batchRenderEffectParameters;
        private ShaderTextureIds effectTextureIds;
        private ColorTargetIds effectTargetIds;
        private RenderEffectPass? activeRenderEffectPass;
        private RenderEffectParameterSnapshot activeRenderEffectParameters;
        private HRenderContext activeRenderEffectContext;
        private HRenderContext currentContext = HRenderContext.Screen;
        private int activeRenderEffectProgram;
        private int nextTextureId = 1;
        private Transform2D? currentTransform;
        private bool disposed;
        public WebGPUGraphicsDriver(IWebGPUGraphicsHost host, int width, int height)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            meshStore = new(host.CreateMesh, host.CreateDynamicMesh, host.UpdateMeshVertices, host.DeleteMesh);
            BackBufferWidth = Math.Max(1, width);
            BackBufferHeight = Math.Max(1, height);
            PreferredBackBufferWidth = BackBufferWidth;
            PreferredBackBufferHeight = BackBufferHeight;
            BackBufferImage = CreateImage(BackBufferWidth, BackBufferHeight);
            this.renderDevice = new WebGPURenderDevice(this);
            if (host is IWebGPUComputeHost computeHost && computeHost.GetComputeLimit(WebGPUComputeLimit.WorkgroupSizeX) > 0)
                this.computeDevice = new WebGPUComputeDevice(this, computeHost);
        }

        public DeviceImage BackBufferImage { get; private set; }
        public RenderDevice RenderDevice => this.renderDevice;
        public object NativeSpriteBatch => this;
        public object NativeGraphicsDevice => this;
        public int BackBufferWidth { get; private set; }
        public int BackBufferHeight { get; private set; }
        public int DisplayWidth => BackBufferWidth;
        public int DisplayHeight => BackBufferHeight;
        public bool CanToggleFullScreen => this.host.CanToggleFullScreen;
        public bool IsFullScreen { get; private set; }
        public int PreferredBackBufferWidth { get; private set; }
        public int PreferredBackBufferHeight { get; private set; }
        public int ViewportWidth => BackBufferWidth;
        public int ViewportHeight => BackBufferHeight;
        public bool SupportsRenderEffects => true;

        public bool ConsumesUploadBeforeReturn => true;
        public bool NeedsAssetPixelSource(string encoding) => true;

        public bool SupportsAssetTexture(string encoding,IReadOnlyList<Assets.AssetMip> mips)
        {
            if (!host.SupportsAssetTexture(encoding)) return false;
            var format = Assets.AssetTextureCodec.Format(encoding);
            return mips[0].Width % format.BlockWidth == 0 && mips[0].Height % format.BlockHeight == 0;
        }

        public unsafe DeviceImage CreateAssetTexture(string encoding,IReadOnlyList<Assets.AssetMip> mips,ReadOnlyMemory<byte> data)
        {
            var first = mips[0];
            var image = new WebGPUDeviceImage(this,first.Width,first.Height);
            var texture = AssignTexture(image,false,false);
            try
            {
                SubmitPendingDraws();
                for (int i = 0; i < mips.Count; i++)
                {
                    var m = mips[i];
                    fixed (byte* ptr = data.Span.Slice(checked((int)m.Offset),m.Length))
                        if (!host.UploadAssetMip(texture.Id,encoding,i,mips.Count,m.Width,m.Height,(nint)ptr,m.Length))
                            throw new InvalidOperationException($"WebGPU texture upload failed for {encoding} mip {i}.");
                }
                texture.AllocatedOnGpu = true;
                texture.AllocatedWidth = first.Width;
                texture.AllocatedHeight = first.Height;
                texture.HasExternalContent = true;
                return image;
            }
            catch { image.Dispose(); throw; }
        }

        public DeviceImage CreateImage(int width, int height)
        {
            DeviceImage image = new WebGPUDeviceImage(this, Math.Max(1, width), Math.Max(1, height));
            AssignTexture(image, false);
            return image;
        }

        public DeviceImage CreateImage(ReadOnlySpan<ushort> pixels, int width, int height, PixelFormat format)
        {
            byte[] rgba = Assets.AssetTextureUpload.ExpandPackedPixels(pixels, width, height, format);
            DeviceImage image = CreateImage(width, height);
            try
            {
                MarkBitsChanged(image);
                UploadTextureImmediately(GetTexture(image), (uint)RawTextureFormat.Rgba8888, rgba, new Rect(0, 0, width, height), uploadedRgba: true, uploadedData: false, image.BitsChangedCount);
                return image;
            }
            catch { image.Dispose(); throw; }
        }

        public DeviceImage CreateRenderTarget(int width, int height)
        {
            DeviceImage image = CreateImage(width, height);
            WebGPUTexture texture = GetTexture(image);
            texture.IsRenderTarget = true;
            texture.HasRenderTargetContent = false;
            return image;
        }

        public Image CreateImage(Image parent, int s, int t, int width, int height)
        {
            return new Image(parent, s, t, width, height);
        }

        DeviceImage IMultisampleRenderTargetDriver.TryCreateMultisampleRenderTarget(int width, int height)
        {
            DeviceImage image = CreateRenderTarget(width, height);
            var texture = GetTexture(image);
            try
            {
                SubmitPendingDraws();
                if (this.host.AllocateMultisampleTexture(texture.Id, width, height))
                {
                    texture.AllocatedOnGpu = true;
                    return image;
                }
                image.Dispose();
                return null!;
            }
            catch
            {
                image.Dispose();
                throw;
            }
        }

        public DeviceImage CreateImageFromNativeTexture(object nativeTexture, int s, int t, int width, int height)
        {
            if (nativeTexture is not WebGPUDeviceImage owner)
            {
                return nativeTexture as DeviceImage ?? CreateImage(width, height);
            }

            ObjectDisposedException.ThrowIf(owner.IsDisposed, owner);
            if (!ReferenceEquals(owner.GraphicsDriver, this))
                throw new ArgumentException("Texture belongs to another graphics driver.", nameof(nativeTexture));
            return new WebGPUDeviceImage(this, owner, s, t, width, height);
        }

        public DeviceImage CreateImageFromNativeRenderTarget(object nativeRenderTarget)
        {
            return nativeRenderTarget as DeviceImage ?? CreateImage(BackBufferWidth, BackBufferHeight);
        }

        public DeviceImage CreateImageCopy(Image image)
        {
            if (Assets.AssetImage.TryCopy(this, image, out var assetCopy)) return assetCopy;
            DeviceImage copy = CreateImage(image.GetWidth(), image.GetHeight());
            int[] data = new int[copy.Width * copy.Height];
            GetImageData(image, data);
            SetImageData(copy, data);
            return copy;
        }

        public void GetImageData(Image image, int[] data)
        {
            if (Assets.AssetImage.Read(this, image, data)) return;
            if (TryResolveDeviceImage(image, out DeviceImage? deviceImage, out int sourceX, out int sourceY))
            {
                WebGPUTexture texture = GetTexture(deviceImage!);
                byte[] rgba = ReadTextureData(texture);
                CopyReadback(image, data, sourceX, sourceY, texture.Width, rgba);

                return;
            }

            if (!TryResolveMemorySource(image, out MemoryImage? memorySource, out int memorySourceX, out int memorySourceY))
            {
                Array.Clear(data);
                return;
            }

            int[] sourceBits = memorySource!.Bits!;
            int width = Math.Min(image.GetWidth(), data.Length);
            int height = data.Length == 0 ? 0 : Math.Min(image.GetHeight(), data.Length / Math.Max(1, width));
            int stride = memorySource.ActualWidth > 0 ? memorySource.ActualWidth : memorySource.Width;
            for (int y = 0; y < height; y++)
            {
                int srcRow = (memorySourceY + y) * stride + memorySourceX;
                int dstRow = y * width;
                int copyCount = Math.Min(width, Math.Min(data.Length - dstRow, sourceBits.Length - srcRow));
                if (copyCount > 0)
                {
                    for (int x = 0; x < copyCount; x++)
                    {
                        data[dstRow + x] = SwapPackedRedBlue(sourceBits[srcRow + x]);
                    }
                }
            }
        }

        public async ValueTask GetImageDataAsync(Image image, int[] data)
        {
            if (Assets.AssetImage.ReadImmutable(image, data)) return;
            if (!TryResolveDeviceImage(image, out var deviceImage, out int x, out int y))
            {
                GetImageData(image, data);
                return;
            }
            SubmitPendingDraws();
            var texture = GetTexture(deviceImage!);
            var rgba = new byte[checked(texture.Width * texture.Height * 4)];
            var pin = System.Runtime.InteropServices.GCHandle.Alloc(rgba, System.Runtime.InteropServices.GCHandleType.Pinned);
            try
            {
                if (!await host.ReadTextureAsync(texture.Id, texture.Width, texture.Height, pin.AddrOfPinnedObject(), rgba.Length))
                    throw new InvalidOperationException("WebGPU texture readback failed.");
            }
            finally { pin.Free(); }
            CopyReadback(image, data, x, y, texture.Width, rgba);
        }

        private static void CopyReadback(Image image, int[] data, int sourceX, int sourceY, int stride, byte[] rgba)
        {
            int deviceWidth = Math.Min(image.GetWidth(), data.Length);
            int deviceHeight = data.Length == 0 ? 0 : Math.Min(image.GetHeight(), data.Length / Math.Max(1, deviceWidth));
            for (int y = 0; y < deviceHeight; y++)
            {
                int sourceRow = ((sourceY + y) * stride + sourceX) * 4;
                int destinationRow = y * deviceWidth;
                for (int x = 0; x < deviceWidth && sourceRow + x * 4 + 3 < rgba.Length; x++)
                {
                    int sourceOffset = sourceRow + x * 4;
                    data[destinationRow + x] = rgba[sourceOffset] | (rgba[sourceOffset + 1] << 8) | (rgba[sourceOffset + 2] << 16) | (rgba[sourceOffset + 3] << 24);
                }
            }

        }

        public void SetImageData(Image image, int[] data)
        {
            if (Assets.AssetImage.Write(this, image, null, data)) return;
            SetImageData(image, null, data);
        }

        public void SetImageData(Image image, Rect? destination, Array data)
        {
            if (image?.GetRenderSource() is DeviceImage { ActualSampleCount: > 1 })
                throw new NotSupportedException("Draw into a multisampled scene target to change its pixels.");
            if (Assets.AssetImage.Write(this, image, destination, data)) return;
            if (image is not MemoryImage memoryImage)
            {
                return;
            }

            Rect rect = destination ?? new Rect(0, 0, memoryImage.Width, memoryImage.Height);
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            if (memoryImage is not DeviceImage)
            {
                int[] packed = ConvertToPackedArgb(data, rect.Width, rect.Height);
                EnsureBits(memoryImage);
                int stride = memoryImage.ActualWidth > 0 ? memoryImage.ActualWidth : memoryImage.Width;
                for (int y = 0; y < rect.Height; y++)
                {
                    int dstRow = (rect.Y + y) * stride + rect.X;
                    int srcRow = y * rect.Width;
                    int copyCount = Math.Min(rect.Width, Math.Min(memoryImage.Bits.Length - dstRow, packed.Length - srcRow));
                    if (copyCount > 0)
                    {
                        Array.Copy(packed, srcRow, memoryImage.Bits, dstRow, copyCount);
                    }
                }
            }

            MarkBitsChanged(memoryImage);
            if (memoryImage is DeviceImage uploadImage)
            {
                WebGPUTexture texture = GetTexture(uploadImage);
                byte[] rgba = data is byte[] bytes && bytes.Length == checked(rect.Width * rect.Height * 4)
                    ? bytes : ConvertPackedArgbToRgba(ConvertToPackedArgb(data, rect.Width, rect.Height));
                UploadTextureImmediately(texture, (uint)RawTextureFormat.Rgba8888, rgba, rect, uploadedRgba: true, uploadedData: false, memoryImage.BitsChangedCount);
            }
        }

        internal void SetCompressedImageData(DeviceImage image, uint format, ReadOnlySpan<byte> data)
        {
            SetRawImageData(image, null, format, data);
        }

        internal void SetRawImageData(DeviceImage image, Rect? destination, uint format, ReadOnlySpan<byte> data)
        {
            ArgumentNullException.ThrowIfNull(image);
            WebGPUTexture texture = PrepareRawTexture(image, destination, out Rect rect);
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            UploadTextureImmediately(texture, format, data, rect, uploadedRgba: false, uploadedData: true);
        }

        internal void SetRawImageData(DeviceImage image, Rect? destination, uint format, byte[] data)
        {
            ArgumentNullException.ThrowIfNull(image);
            ArgumentNullException.ThrowIfNull(data);
            SetRawImageData(image, destination, format, data.AsSpan());
        }

        private WebGPUTexture PrepareRawTexture(DeviceImage image, Rect? destination, out Rect rect)
        {
            WebGPUTexture texture = GetTexture(image);
            texture.Width = Math.Max(1, image.ActualWidth > 0 ? image.ActualWidth : image.Width);
            texture.Height = Math.Max(1, image.ActualHeight > 0 ? image.ActualHeight : image.Height);
            rect = destination ?? new Rect(0, 0, texture.Width, texture.Height);
            if (rect.Width > 0 && rect.Height > 0)
            {
                texture.HasRenderTargetContent = false;
                texture.HasExternalContent = true;
                image.Bits = null;
            }

            return texture;
        }

        private static int GetCompressedTextureDimension(int size, uint blockSize, uint minimumBlocks)
        {
            uint blocks = Math.Max(RawTextureFormats.DivideRoundUp(checked((uint)size), blockSize), minimumBlocks);
            return checked((int)(blocks * blockSize));
        }

        public void SetPreferredBackBufferSize(int width, int height)
        {
            PreferredBackBufferWidth = Math.Max(1, width);
            PreferredBackBufferHeight = Math.Max(1, height);
        }

        public void ResizeBackBuffer(int width, int height)
        {
            SetPreferredBackBufferSize(width, height);
            ApplyScreenChanges();
        }

        public void SetFullScreen(bool isFullScreen)
        {
            RequestBrowserFullScreen(isFullScreen);
        }

        public void SetHardwareModeSwitch(bool hardwareModeSwitch)
        {
        }

        public void SetSupportedOrientations(RenderDisplayOrientation supportedOrientations)
        {
        }

        public void ApplyScreenChanges()
        {
            if (PreferredBackBufferWidth == BackBufferWidth && PreferredBackBufferHeight == BackBufferHeight)
            {
                return;
            }

            BackBufferWidth = PreferredBackBufferWidth;
            BackBufferHeight = PreferredBackBufferHeight;
            BackBufferImage.Dispose();
            BackBufferImage = CreateImage(BackBufferWidth, BackBufferHeight);
        }

        public void ToggleFullScreen()
        {
            SetFullScreen(!IsFullScreen);
        }

        public void SetFullScreenState(bool isFullScreen)
        {
            IsFullScreen = isFullScreen;
        }

        private void RequestBrowserFullScreen(bool isFullScreen)
        {
            this.host.SetFullScreen(isFullScreen);
        }

        public void BeginFrame(int drawMode, RenderSortMode sortMode, RenderRasterizerMode rasterizerMode, Transform2D? transform)
        {
            this.currentTransform = transform;
        }

        public void EndFrame()
        {
            FlushBatch();
            this.currentTransform = null;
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
        }

        public void BeginGpuFrame()
        {
        }

        public void Present()
        {
            SubmitPendingDraws();
            this.host.Flush();
        }

        internal void ClearCurrentTarget(HRenderContext context, Color color)
        {
            WebGPUTarget target = ResolveTarget(context, true);
            ClearTarget(target, new Rect(0, 0, target.Width, target.Height), color);
        }

        internal void ClearRect(HRenderContext context, Rect rect)
        {
            WebGPUTarget target = ResolveTarget(context, true);
            Rect targetRect = GetDeviceClipRect(Context, target, rect);
            ClearTarget(target, targetRect, Color.Transparent);
        }

        internal void FillRect(HRenderContext context, Rect rect, Color color, int drawMode)
        {
            if (color.Alpha <= 0 || rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            WebGPUTarget target = ResolveTarget(context, true);
            Span<double> quad = stackalloc double[8]
            {
                rect.X,
                rect.Y,
                rect.X + rect.Width,
                rect.Y,
                rect.X + rect.Width,
                rect.Y + rect.Height,
                rect.X,
                rect.Y + rect.Height
            };
            TransformQuad(target, quad);
            for (int i = 0; i < 4; i++)
            {
                quad[i * 2] += target.OffsetX;
                quad[(i * 2) + 1] += target.OffsetY;
            }

            AppendFillQuad(target, new Rect(0, 0, target.Width, target.Height), color, drawMode, quad);
        }

        internal bool FillPoly(HRenderContext context, ReadOnlySpan<Point> points, int numVertices, Rect? clipRect, Color color, int drawMode, int tx, int ty)
        {
            int count = Math.Min(numVertices, points.Length);
            if (count < 3 || color.Alpha <= 0)
            {
                return false;
            }

            WebGPUTarget target = ResolveTarget(context, true);
            Rect clip = clipRect.HasValue ? GetDeviceClipRect(Context, target, clipRect.Value) : new Rect(0, 0, target.Width, target.Height);
            if (clip.Width <= 0 || clip.Height <= 0)
            {
                return true;
            }

            ConfigureBatch(target, textureId: 0, drawMode, WebGPUPrimitiveType.Triangles, WebGPUShaderType.Standard, clip);
            VertexColor vertexColor = ToVertexColor(color, drawMode == (int)DrawMode.Additive);
            Point origin = points[0];
            for (int i = 1; i + 1 < count; i++)
            {
                AddColorPoint(target, origin.X + tx, origin.Y + ty, vertexColor);
                AddColorPoint(target, points[i].X + tx, points[i].Y + ty, vertexColor);
                AddColorPoint(target, points[i + 1].X + tx, points[i + 1].Y + ty, vertexColor);
            }

            MarkTargetWritten(target);
            return true;
        }

        internal void DrawLine(HRenderContext context, double startX, double startY, double endX, double endY, Color color, int drawMode)
        {
            if (color.Alpha <= 0)
            {
                return;
            }

            WebGPUTarget target = ResolveTarget(context, true);
            TransformPoint(target, ref startX, ref startY);
            TransformPoint(target, ref endX, ref endY);
            Rect clip = new(0, 0, target.Width, target.Height);
            ConfigureBatch(target, textureId: 0, drawMode, WebGPUPrimitiveType.Lines, WebGPUShaderType.Standard, clip);
            VertexColor vertexColor = ToVertexColor(color, drawMode == (int)DrawMode.Additive);
            AddVertex(startX + target.OffsetX, startY + target.OffsetY, 0, 0, vertexColor);
            AddVertex(endX + target.OffsetX, endY + target.OffsetY, 0, 0, vertexColor);
            MarkTargetWritten(target);
        }

        internal void Blt(HRenderContext context, Image image, float x, float y, Rect srcRect, Rect clipRect, Color color, int drawMode)
        {
            RectF destination = new(x, y, srcRect.Width, srcRect.Height);
            DrawTexturedRect(context, image, destination, srcRect, clipRect, color, drawMode, false);
        }

        internal void StretchBlt(HRenderContext context, Image image, Rect destRect, Rect srcRect, Rect clipRect, Color color, int drawMode, bool mirror)
        {
            RectF destination = new(destRect.X, destRect.Y, destRect.Width, destRect.Height);
            DrawTexturedRect(context, image, destination, srcRect, clipRect, color, drawMode, mirror);
        }

        internal void BltRotated(HRenderContext context, Image image, float x, float y, Rect srcRect, Rect clipRect, Color color, int drawMode, double rotation, float rotationCenterX, float rotationCenterY)
        {
            if (!TryResolveTextureSource(image, out WebGPUSource source) || color.Alpha <= 0)
            {
                return;
            }

            (double sin, double cos) = Math.SinCos(rotation);
            double[,] points =
            {
                {
                    0.0,
                    0.0
                },
                {
                    srcRect.Width,
                    0.0
                },
                {
                    srcRect.Width,
                    srcRect.Height
                },
                {
                    0.0,
                    srcRect.Height
                }
            };
            Span<double> quad = stackalloc double[8];
            for (int i = 0; i < 4; i++)
            {
                double localX = points[i, 0] - rotationCenterX;
                double localY = points[i, 1] - rotationCenterY;
                quad[i * 2] = x + rotationCenterX + cos * localX + sin * localY;
                quad[i * 2 + 1] = y + rotationCenterY - sin * localX + cos * localY;
            }

            DrawTexturedQuad(context, source, quad, srcRect, clipRect, color, drawMode, false);
        }

        internal void BltMatrix(HRenderContext context, Image image, float x, float y, ref Transform2D matrix, Rect clipRect, Color color, int drawMode, Rect srcRect)
        {
            if (!TryResolveTextureSource(image, out WebGPUSource source) || color.Alpha <= 0)
            {
                return;
            }

            double halfWidth = srcRect.Width * 0.5;
            double halfHeight = srcRect.Height * 0.5;
            float matrix00 = matrix.M00;
            float matrix01 = matrix.M01;
            float matrix02 = matrix.M02;
            float matrix10 = matrix.M10;
            float matrix11 = matrix.M11;
            float matrix12 = matrix.M12;
            Span<double> quad = stackalloc double[8];
            quad[0] = x + matrix00 * -halfWidth + matrix01 * -halfHeight + matrix02;
            quad[1] = y + matrix10 * -halfWidth + matrix11 * -halfHeight + matrix12;
            quad[2] = x + matrix00 * halfWidth + matrix01 * -halfHeight + matrix02;
            quad[3] = y + matrix10 * halfWidth + matrix11 * -halfHeight + matrix12;
            quad[4] = x + matrix00 * halfWidth + matrix01 * halfHeight + matrix02;
            quad[5] = y + matrix10 * halfWidth + matrix11 * halfHeight + matrix12;
            quad[6] = x + matrix00 * -halfWidth + matrix01 * halfHeight + matrix02;
            quad[7] = y + matrix10 * -halfWidth + matrix11 * halfHeight + matrix12;
            DrawTexturedQuad(context, source, quad, srcRect, clipRect, color, drawMode, false);
        }

        internal void BltTriangles(HRenderContext context, Image texture, Span<InlineArray3<TriVertex>> vertices, int numTriangles, Rect? clipRect, Color color, int drawMode, float tx, float ty)
        {
            // 无纹理的程序化效果（如视野遮罩）仍使用顶点 UV，不能清零。
            WebGPUSource source = default;
            if ((texture != null && !TryResolveTextureSource(texture, out source)) || color.Alpha <= 0)
            {
                return;
            }

            WebGPUTarget target = ResolveTarget(context, true);
            Rect clip = clipRect.HasValue ? GetDeviceClipRect(Context, target, clipRect.Value) : new Rect(0, 0, target.Width, target.Height);
            if (clip.Width <= 0 || clip.Height <= 0)
            {
                return;
            }

            int count = Math.Min(numTriangles, vertices.Length);
            bool additive = drawMode == (int)DrawMode.Additive;
            for (int i = 0; i < count; i++)
            {
                ref InlineArray3<TriVertex> triangle = ref vertices[i];
                double x0 = triangle[0].X + tx;
                double y0 = triangle[0].Y + ty;
                double x1 = triangle[1].X + tx;
                double y1 = triangle[1].Y + ty;
                double x2 = triangle[2].X + tx;
                double y2 = triangle[2].Y + ty;
                TransformPoint(target, ref x0, ref y0);
                TransformPoint(target, ref x1, ref y1);
                TransformPoint(target, ref x2, ref y2);
                AppendTexturedTriangle(target, source.TextureId, clip, drawMode, VertexColorFromVertexOrDefault(triangle[0], color, additive), x0 + target.OffsetX, y0 + target.OffsetY, texture == null ? triangle[0].U : AdjustTriangleU(source, triangle[0].U), texture == null ? triangle[0].V : AdjustTriangleV(source, triangle[0].V), VertexColorFromVertexOrDefault(triangle[1], color, additive), x1 + target.OffsetX, y1 + target.OffsetY, texture == null ? triangle[1].U : AdjustTriangleU(source, triangle[1].U), texture == null ? triangle[1].V : AdjustTriangleV(source, triangle[1].V), VertexColorFromVertexOrDefault(triangle[2], color, additive), x2 + target.OffsetX, y2 + target.OffsetY, texture == null ? triangle[2].U : AdjustTriangleU(source, triangle[2].U), texture == null ? triangle[2].V : AdjustTriangleV(source, triangle[2].V));
            }
        }

        internal void SetRenderEffectState(RenderEffectPass pass, in RenderEffectParameterSnapshot parameters, HRenderContext context)
        {
            FlushBatch();
            this.activeRenderEffectPass = pass;
            this.activeRenderEffectParameters = parameters;
            this.activeRenderEffectContext = context;
            this.activeRenderEffectProgram = 0;
            if (pass == null)
            {
                return;
            }

            effectTextureIds = default;
            effectTargetIds = default;
            for (int i = 0; i < pass.TextureSlots.Length; i++)
            {
                if (pass.TextureSlots[i] is not { } image) continue;
                if (context.ContainsTarget(image) || !TryResolveTextureSource(image, out var source))
                    throw new ArgumentException("Invalid sampled effect texture.");
                effectTextureIds[i] = source.TextureId;
            }
            for (int i = 1; i < context.TargetCount; i++)
            {
                if (!TryResolveDeviceImage(context.GetTarget(i), out var image, out _, out _) || image == null)
                    throw new ArgumentException("Invalid offscreen color attachment.");
                var extra = GetTexture(image);
                if (extra.Driver != this || !extra.IsRenderTarget) throw new ArgumentException("Expected a render target from this device.");
                EnsureTextureAllocated(extra);
                effectTargetIds[i] = extra.Id;
            }
            if (!this.renderEffectPrograms.TryGetValue(pass, out this.activeRenderEffectProgram))
            {
                this.activeRenderEffectProgram = this.host.CreateRenderEffectProgram(pass.VertexShader.GetSourceText(), pass.VertexShader.EntryPoint, pass.PixelShader.GetSourceText(), pass.PixelShader.EntryPoint);
                this.renderEffectPrograms.Add(pass, this.activeRenderEffectProgram);
            }
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            SubmitPendingDraws();
            this.computeDevice?.DisposeResources();
            meshStore.Dispose();
            foreach (int programId in this.renderEffectPrograms.Values)
            {
                this.host.DeleteRenderEffectProgram(programId);
            }

            this.renderEffectPrograms.Clear();
            BackBufferImage.Dispose();
            this.host.Flush();
        }

        private static void EnsureBits(MemoryImage image)
        {
            if (image.Bits != null)
            {
                return;
            }

            image.Create(Math.Max(1, image.Width), Math.Max(1, image.Height));
        }

        private WebGPUTexture AssignTexture(DeviceImage image, bool isRenderTarget, bool allocate = true)
        {
            int width = image.ActualWidth > 0 ? image.ActualWidth : image.Width;
            int height = image.ActualHeight > 0 ? image.ActualHeight : image.Height;
            WebGPUTexture texture = new(this, this.nextTextureId++, width, height, isRenderTarget);
            if (allocate) EnsureTextureAllocated(texture);
            image.SetNativeData(texture, true);
            return texture;
        }

        private WebGPUTexture GetTexture(DeviceImage image)
        {
            if (image.NativeImageData is WebGPUTexture texture && !texture.IsDisposed)
            {
                texture.Width = Math.Max(1, image.ActualWidth > 0 ? image.ActualWidth : image.Width);
                texture.Height = Math.Max(1, image.ActualHeight > 0 ? image.ActualHeight : image.Height);
                return texture;
            }

            return AssignTexture(image, false);
        }

        private WebGPUTarget ResolveTarget(HRenderContext context, bool createRenderTarget)
        {
            this.currentContext = context;
            if (context.IsScreen)
            {
                return new WebGPUTarget(0, BackBufferWidth, BackBufferHeight, 0, 0, null, 0, true, Context.GetTargetScales(context));
            }

            if (!TryResolveDeviceImage(context.Image, out DeviceImage? image, out int offsetX, out int offsetY))
            {
                return new WebGPUTarget(0, BackBufferWidth, BackBufferHeight, 0, 0, null, 0, false, null);
            }

            DeviceImage targetImage = image!;
            WebGPUTexture texture = GetTexture(targetImage);
            if (createRenderTarget)
            {
                texture.IsRenderTarget = true;
            }

            return new WebGPUTarget(texture.Id, texture.Width, texture.Height, offsetX, offsetY, texture, targetImage.BitsChangedCount, false, Context.GetTargetScales(context));
        }

        private Rect GetDeviceClipRect(RenderContext Context, WebGPUTarget target, Rect rect)
        {
            Rect offsetRect = new(rect.X + target.OffsetX, rect.Y + target.OffsetY, rect.Width, rect.Height);
            if (target.Scales == null)
            {
                return offsetRect.Intersection(new Rect(0, 0, target.Width, target.Height));
            }

            Rect transformed = TransformRect(target, offsetRect);
            return transformed.Intersection(new Rect(0, 0, target.Width, target.Height));
        }

        private bool TryResolveTextureSource(Image image, out WebGPUSource source)
        {
            source = default;
            if (!TryResolveDeviceImage(image, out DeviceImage? deviceImage, out int sourceX, out int sourceY))
            {
                return false;
            }

            WebGPUTexture texture = GetTexture(deviceImage!);
            bool hasFreshRenderTargetContent = texture.IsRenderTarget && texture.HasRenderTargetContent && texture.RenderTargetBitsVersion == deviceImage!.BitsChangedCount;
            if (hasFreshRenderTargetContent)
            {
                EnsureTextureAllocated(texture);
            }
            else if (deviceImage!.Bits != null)
            {
                UploadMemoryTexture(deviceImage, texture);
            }
            else if (texture.HasExternalContent)
            {
                if (!texture.AllocatedOnGpu)
                {
                    EnsureTextureAllocated(texture);
                }
            }
            else if (texture.IsRenderTarget)
            {
                EnsureTextureAllocated(texture);
            }

            // WebGPU textures and render attachments both use a top-left image origin.
            source = new WebGPUSource(texture.Id, texture.Width, texture.Height, sourceX, sourceY, image.GetWidth() * (image.InvScale > 0f ? image.InvScale : 1f), image.GetHeight() * (image.InvScale > 0f ? image.InvScale : 1f), image.InvScale > 0f ? image.InvScale : 1f, false);
            return true;
        }

        private static bool TryResolveDeviceImage(Image image, out DeviceImage? deviceImage, out int sourceX, out int sourceY)
        {
            deviceImage = null;
            sourceX = 0;
            sourceY = 0;
            Image? current = image;
            for (int depth = 0; current != null && depth < 32; depth++)
            {
                sourceX += current.S;
                sourceY += current.T;
                if (current is DeviceImage candidate)
                {
                    if (candidate is WebGPUDeviceImage && candidate.IsDisposed)
                        return false;
                    deviceImage = candidate;
                    return true;
                }

                current = current.ParentImage;
            }

            return false;
        }

        private void UploadMemoryTexture(DeviceImage image, WebGPUTexture texture)
        {
            int version = image.BitsChangedCount;
            if (texture.UploadedBitsVersion == version)
            {
                return;
            }

            texture.HasRenderTargetContent = false;
            texture.HasExternalContent = false;
            texture.Width = Math.Max(1, image.ActualWidth > 0 ? image.ActualWidth : image.Width);
            texture.Height = Math.Max(1, image.ActualHeight > 0 ? image.ActualHeight : image.Height);
            byte[] rgba = ConvertPackedArgbToRgba(image, texture.Width, texture.Height);
            UploadTextureImmediately(texture, (uint)RawTextureFormat.Rgba8888, rgba, new Rect(0, 0, texture.Width, texture.Height), uploadedRgba: true, uploadedData: false, version);
        }

        private void EnsureTextureAllocated(WebGPUTexture texture)
        {
            if (texture.AllocatedOnGpu && texture.AllocatedWidth == texture.Width && texture.AllocatedHeight == texture.Height)
            {
                return;
            }

            SubmitPendingDraws();
            if (texture.AllocatedOnGpu)
            {
                this.host.DeleteTexture(texture.Id);
                texture.AllocatedOnGpu = false;
            }

            if (!this.host.AllocateTexture(texture.Id, texture.Width, texture.Height))
            {
                throw new InvalidOperationException($"WebGPU failed to allocate texture {texture.Id} ({texture.Width}x{texture.Height}).");
            }

            texture.AllocatedOnGpu = true;
            texture.AllocatedWidth = texture.Width;
            texture.AllocatedHeight = texture.Height;
        }

        private unsafe void UploadTextureImmediately(WebGPUTexture texture, uint format, ReadOnlySpan<byte> data, Rect uploadRegion, bool uploadedRgba, bool uploadedData, int uploadedBitsVersion = -1)
        {
            if (texture.IsDisposed)
            {
                throw new ObjectDisposedException(nameof(texture));
            }

            if (data.IsEmpty || uploadRegion.Width <= 0 || uploadRegion.Height <= 0)
            {
                throw new ArgumentException("Texture upload data and region must not be empty.", nameof(data));
            }

            EnsureTextureAllocated(texture);
            SubmitPendingDraws();
            bool uploaded;
            fixed (byte* dataPointer = data)
            {
                uploaded = this.host.UploadTexture(texture.Id, texture.Width, texture.Height, format, (nint)dataPointer, data.Length, uploadRegion.X, uploadRegion.Y, uploadRegion.Width, uploadRegion.Height);
            }

            if (!uploaded)
            {
                throw new InvalidOperationException($"WebGPU failed to upload texture {texture.Id}, format={format}, " + $"region={uploadRegion.X},{uploadRegion.Y},{uploadRegion.Width}x{uploadRegion.Height}.");
            }

            texture.AllocatedOnGpu = true;
            if (uploadedRgba)
            {
                texture.HasExternalContent = false;
                texture.UploadedBitsVersion = uploadedBitsVersion;
            }
            else if (uploadedData)
            {
                texture.HasExternalContent = true;
            }
        }

        internal void DeleteTexture(WebGPUTexture texture)
        {
            if (texture == null || texture.IsDisposed)
            {
                return;
            }

            SubmitPendingDraws();
            this.host.DeleteTexture(texture.Id);
            texture.IsDisposed = true;
            texture.AllocatedOnGpu = false;
            texture.AllocatedWidth = 0;
            texture.AllocatedHeight = 0;
        }

        private unsafe byte[] ReadTextureData(WebGPUTexture texture)
        {
            if (texture == null || texture.IsDisposed)
            {
                return Array.Empty<byte>();
            }

            SubmitPendingDraws();
            byte[] rgba = new byte[checked(texture.Width * texture.Height * 4)];
            fixed (byte* destination = rgba)
            {
                if (!this.host.ReadTexture(texture.Id, texture.Width, texture.Height, (nint)destination, rgba.Length))
                {
                    throw new InvalidOperationException($"Texture {texture.Id} requires GetImageDataAsync for GPU readback.");
                }
            }

            return rgba;
        }

        private void DrawTexturedRect(HRenderContext context, Image image, RectF destination, Rect srcRect, Rect clipRect, Color color, int drawMode, bool mirror)
        {
            if (!TryResolveTextureSource(image, out WebGPUSource source) || color.Alpha <= 0)
            {
                return;
            }

            Span<double> quad = stackalloc double[8];
            quad[0] = destination.X;
            quad[1] = destination.Y;
            quad[2] = destination.X + destination.Width;
            quad[3] = destination.Y;
            quad[4] = destination.X + destination.Width;
            quad[5] = destination.Y + destination.Height;
            quad[6] = destination.X;
            quad[7] = destination.Y + destination.Height;
            DrawTexturedQuad(context, source, quad, srcRect, clipRect, color, drawMode, mirror);
        }

        private void DrawTexturedQuad(HRenderContext context, WebGPUSource source, Span<double> quad, Rect srcRect, Rect clipRect, Color color, int drawMode, bool mirror)
        {
            WebGPUTarget target = ResolveTarget(context, true);
            Rect clip = GetDeviceClipRect(Context, target, clipRect);
            if (clip.Width <= 0 || clip.Height <= 0 || srcRect.Width <= 0 || srcRect.Height <= 0)
            {
                return;
            }

            double sourceLeft = (source.OffsetX + srcRect.X * source.InvScale) / source.Width;
            double sourceTop = (source.OffsetY + srcRect.Y * source.InvScale) / source.Height;
            double sourceRight = (source.OffsetX + (srcRect.X + srcRect.Width) * source.InvScale) / source.Width;
            double sourceBottom = (source.OffsetY + (srcRect.Y + srcRect.Height) * source.InvScale) / source.Height;
            if (source.FlipY)
            {
                sourceTop = 1.0 - sourceTop;
                sourceBottom = 1.0 - sourceBottom;
            }

            if (mirror)
            {
                (sourceLeft, sourceRight) = (sourceRight, sourceLeft);
            }

            TransformQuad(target, quad);
            AppendTexturedQuad(target, source.TextureId, clip, drawMode, color, quad[0] + target.OffsetX, quad[1] + target.OffsetY, sourceLeft, sourceTop, quad[2] + target.OffsetX, quad[3] + target.OffsetY, sourceRight, sourceTop, quad[4] + target.OffsetX, quad[5] + target.OffsetY, sourceRight, sourceBottom, quad[6] + target.OffsetX, quad[7] + target.OffsetY, sourceLeft, sourceBottom);
        }

        private Rect TransformRect(WebGPUTarget target, Rect rect)
        {
            if (target.IsScreen && rect.X == 0 && rect.Y == 0 && rect.Width >= target.Width && rect.Height >= target.Height)
            {
                return new Rect(0, 0, target.Width, target.Height);
            }

            if (!HasTargetTransform(target))
            {
                return rect;
            }

            Span<double> quad = stackalloc double[8];
            quad[0] = rect.X;
            quad[1] = rect.Y;
            quad[2] = rect.X + rect.Width;
            quad[3] = rect.Y;
            quad[4] = rect.X + rect.Width;
            quad[5] = rect.Y + rect.Height;
            quad[6] = rect.X;
            quad[7] = rect.Y + rect.Height;
            TransformQuad(target, quad);
            double minX = Math.Min(Math.Min(quad[0], quad[2]), Math.Min(quad[4], quad[6]));
            double minY = Math.Min(Math.Min(quad[1], quad[3]), Math.Min(quad[5], quad[7]));
            double maxX = Math.Max(Math.Max(quad[0], quad[2]), Math.Max(quad[4], quad[6]));
            double maxY = Math.Max(Math.Max(quad[1], quad[3]), Math.Max(quad[5], quad[7]));
            int x = (int)Math.Floor(minX);
            int y = (int)Math.Floor(minY);
            return new Rect(x, y, Math.Max(0, (int)Math.Ceiling(maxX) - x), Math.Max(0, (int)Math.Ceiling(maxY) - y));
        }

        private void TransformQuad(WebGPUTarget target, Span<double> quad)
        {
            Transform2D? current = GetCurrentTransform(target);
            for (int i = 0; i < 4; i++)
            {
                double x = quad[i * 2];
                double y = quad[(i * 2) + 1];
                ApplyTargetTransform(target, current, ref x, ref y);
                quad[i * 2] = x;
                quad[(i * 2) + 1] = y;
            }
        }

        private void TransformPoint(WebGPUTarget target, ref double x, ref double y)
        {
            Transform2D? current = GetCurrentTransform(target);
            ApplyTargetTransform(target, current, ref x, ref y);
        }

        private Transform2D? GetCurrentTransform(WebGPUTarget target)
        {
            if (target.Scales == null)
            {
                return null;
            }

            return Context.TransformStack.Count > 0 ? Context.TransformStack.Peek() : this.currentTransform;
        }

        private bool HasTargetTransform(WebGPUTarget target)
        {
            return GetCurrentTransform(target).HasValue || target.Scales != null;
        }

        private void ApplyTargetTransform(WebGPUTarget target, Transform2D? transform, ref double x, ref double y)
        {
            if (transform.HasValue)
            {
                double oldX = x;
                double oldY = y;
                Transform2D matrix = transform.Value;
                x = (matrix.M00 * oldX) + (matrix.M01 * oldY) + matrix.M02;
                y = (matrix.M10 * oldX) + (matrix.M11 * oldY) + matrix.M12;
            }

            ScreenScales? scales = target.Scales;
            if (scales == null)
            {
                return;
            }

            x = (x * scales.ScaleRatioX) + scales.TranslationX;
            y = (y * scales.ScaleRatioY) + scales.TranslationY;
        }

        private void ClearTarget(WebGPUTarget target, Rect clip, Color color)
        {
            if (clip.Width <= 0 || clip.Height <= 0)
            {
                return;
            }

            SubmitPendingDraws();
            this.host.Clear(target.Id, target.Width, target.Height, clip.X, clip.Y, clip.Width, clip.Height, Math.Clamp(color.Red, 0, 255) / 255f, Math.Clamp(color.Green, 0, 255) / 255f, Math.Clamp(color.Blue, 0, 255) / 255f, Math.Clamp(color.Alpha, 0, 255) / 255f);
            MarkTargetWritten(target);
        }

        private void ConfigureBatch(WebGPUTarget target, int textureId, int drawMode, WebGPUPrimitiveType primitiveType, WebGPUShaderType shaderType, Rect clip)
        {
            // Additive is encoded in vertex alpha and uses the normal blend state.
            drawMode = drawMode == (int)DrawMode.Additive ? (int)DrawMode.Normal : drawMode;
            if (this.activeRenderEffectPass != null && this.currentContext == this.activeRenderEffectContext)
            {
                shaderType = (WebGPUShaderType)this.activeRenderEffectProgram;
                this.batchRenderEffectParameters = this.activeRenderEffectParameters;
            }

            if (this.batchConfigured && this.batchTarget.Equals(target) && this.batchTextureId == textureId && this.batchDrawMode == drawMode && this.batchPrimitiveType == primitiveType && this.batchShaderType == shaderType && this.batchClip.Equals(clip))
            {
                return;
            }

            FlushBatch();
            this.batchConfigured = true;
            this.batchTarget = target;
            this.batchTextureId = textureId;
            this.batchDrawMode = drawMode;
            this.batchPrimitiveType = primitiveType;
            this.batchShaderType = shaderType;
            this.batchClip = clip;
            this.batchStartVertex = this.vertexCount;
        }

        private void FlushBatch()
        {
            if (!this.batchConfigured || this.vertexCount == this.batchStartVertex)
            {
                this.batchConfigured = false;
                this.batchStartVertex = this.vertexCount;
                return;
            }

            EnsureCommandCapacity(1);
            ref readonly RenderEffectParameterSnapshot effectConstants = ref this.batchRenderEffectParameters;
            this.drawCommands[this.drawCommandCount++] = new WebGPUDrawCommand
            {
                ShaderType = (int)this.batchShaderType,
                PrimitiveType = (int)this.batchPrimitiveType,
                TargetId = this.batchTarget.Id,
                TargetWidth = this.batchTarget.Width,
                TargetHeight = this.batchTarget.Height,
                TextureId = this.batchTextureId,
                FirstVertex = this.batchStartVertex,
                VertexCount = this.vertexCount - this.batchStartVertex,
                DrawMode = this.batchDrawMode,
                ScissorEnabled = this.batchClip.Width > 0 && this.batchClip.Height > 0 ? 1 : 0,
                ScissorX = this.batchClip.X,
                ScissorY = this.batchClip.Y,
                ScissorWidth = this.batchClip.Width,
                ScissorHeight = this.batchClip.Height,
                Targets = (int)this.batchShaderType > 0 ? effectTargetIds : default,
                Textures = (int)this.batchShaderType > 0 ? effectTextureIds : default,
                Constants = effectConstants
            };
            if ((int)this.batchShaderType > 0)
                for (int i = 1; i < activeRenderEffectContext.TargetCount; i++)
                    if (TryResolveDeviceImage(activeRenderEffectContext.GetTarget(i), out var image, out _, out _) && image != null)
                    {
                        var target = GetTexture(image);
                        target.HasRenderTargetContent = true;
                        target.RenderTargetBitsVersion = image.BitsChangedCount;
                    }
            this.batchConfigured = false;
            this.batchStartVertex = this.vertexCount;
        }

        private unsafe void SubmitPendingDraws()
        {
            FlushBatch();
            if (this.drawCommandCount == 0)
            {
                this.vertexCount = 0;
                this.batchStartVertex = 0;
                return;
            }

            fixed (WebGPUVertex* vertexPointer = this.vertices)
            fixed (WebGPUDrawCommand* commandPointer = this.drawCommands)
            {
                this.host.SubmitDraws((nint)vertexPointer, this.vertexCount, (nint)commandPointer, this.drawCommandCount);
            }

            this.vertexCount = 0;
            this.drawCommandCount = 0;
            this.batchStartVertex = 0;
        }

        private void EnsureVertexCapacity(int additionalVertices)
        {
            int required = checked(this.vertexCount + additionalVertices);
            if (required <= this.vertices.Length)
            {
                return;
            }

            int capacity = this.vertices.Length;
            while (capacity < required)
            {
                capacity = checked(capacity * 2);
            }

            Array.Resize(ref this.vertices, capacity);
        }

        private void EnsureCommandCapacity(int additionalCommands)
        {
            int required = checked(this.drawCommandCount + additionalCommands);
            if (required <= this.drawCommands.Length)
            {
                return;
            }

            int capacity = this.drawCommands.Length;
            while (capacity < required)
            {
                capacity = checked(capacity * 2);
            }

            Array.Resize(ref this.drawCommands, capacity);
        }

        private void AddVertex(double x, double y, double u, double v, VertexColor color)
        {
            EnsureVertexCapacity(1);
            if ((int)this.batchShaderType > (int)WebGPUShaderType.Standard)
            {
                x = 2.0 * x / Math.Max(1, this.batchTarget.Width) - 1.0;
                y = 1.0 - 2.0 * y / Math.Max(1, this.batchTarget.Height);
            }

            this.vertices[this.vertexCount++] = new WebGPUVertex((float)x, (float)y, (float)u, (float)v, color.Red, color.Green, color.Blue, color.Alpha);
        }

        private void AddColorPoint(WebGPUTarget target, double x, double y, VertexColor color)
        {
            TransformPoint(target, ref x, ref y);
            AddVertex(x + target.OffsetX, y + target.OffsetY, 0f, 0f, color);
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

        private void AppendClear(WebGPUTarget target, Rect clip, Color color)
        {
            ClearTarget(target, clip, color);
        }

        private void AppendFillQuad(WebGPUTarget target, Rect clip, Color color, int drawMode, ReadOnlySpan<double> quad)
        {
            ConfigureBatch(target, textureId: 0, drawMode, WebGPUPrimitiveType.Triangles, WebGPUShaderType.Standard, clip);
            VertexColor vertexColor = ToVertexColor(color, drawMode == (int)DrawMode.Additive);
            AddVertex(quad[0], quad[1], 0f, 0f, vertexColor);
            AddVertex(quad[2], quad[3], 0f, 0f, vertexColor);
            AddVertex(quad[4], quad[5], 0f, 0f, vertexColor);
            AddVertex(quad[0], quad[1], 0f, 0f, vertexColor);
            AddVertex(quad[4], quad[5], 0f, 0f, vertexColor);
            AddVertex(quad[6], quad[7], 0f, 0f, vertexColor);
            MarkTargetWritten(target);
        }

        private void AppendTexturedQuad(WebGPUTarget target, int textureId, Rect clip, int drawMode, Color color, double x0, double y0, double u0, double v0, double x1, double y1, double u1, double v1, double x2, double y2, double u2, double v2, double x3, double y3, double u3, double v3)
        {
            ConfigureBatch(target, textureId, drawMode, WebGPUPrimitiveType.Triangles, WebGPUShaderType.Standard, clip);
            VertexColor vertexColor = ToVertexColor(color, drawMode == (int)DrawMode.Additive);
            AddVertex(x0, y0, u0, v0, vertexColor);
            AddVertex(x1, y1, u1, v1, vertexColor);
            AddVertex(x2, y2, u2, v2, vertexColor);
            AddVertex(x0, y0, u0, v0, vertexColor);
            AddVertex(x2, y2, u2, v2, vertexColor);
            AddVertex(x3, y3, u3, v3, vertexColor);
            MarkTargetWritten(target);
        }

        private void AppendTexturedTriangle(WebGPUTarget target, int textureId, Rect clip, int drawMode, VertexColor color0, double x0, double y0, double u0, double v0, VertexColor color1, double x1, double y1, double u1, double v1, VertexColor color2, double x2, double y2, double u2, double v2)
        {
            ConfigureBatch(target, textureId, drawMode, WebGPUPrimitiveType.Triangles, WebGPUShaderType.Standard, clip);
            AddVertex(x0, y0, u0, v0, color0);
            AddVertex(x1, y1, u1, v1, color1);
            AddVertex(x2, y2, u2, v2, color2);
            MarkTargetWritten(target);
        }

        private static void MarkTargetWritten(WebGPUTarget target)
        {
            if (target.Texture == null)
            {
                return;
            }

            target.Texture.IsRenderTarget = true;
            target.Texture.HasRenderTargetContent = true;
            target.Texture.RenderTargetBitsVersion = target.BitsVersion;
            target.Texture.AllocatedOnGpu = true;
        }

        private static VertexColor VertexColorFromVertexOrDefault(TriVertex vertex, Color fallback, bool additive)
        {
            return vertex.Color == 0 ? ToVertexColor(fallback, additive) : ToPackedVertexColor(vertex.Color, additive);
        }

        private static double AdjustTriangleU(WebGPUSource source, float u)
        {
            return (source.OffsetX + u * source.SourceWidth) / source.Width;
        }

        private static double AdjustTriangleV(WebGPUSource source, float v)
        {
            double adjusted = (source.OffsetY + v * source.SourceHeight) / source.Height;
            return source.FlipY ? 1.0 - adjusted : adjusted;
        }

        private static byte[] ConvertPackedArgbToRgba(MemoryImage image, int width, int height)
        {
            EnsureBits(image);
            int stride = image.ActualWidth > 0 ? image.ActualWidth : image.Width;
            byte[] rgba = new byte[width * height * 4];
            int dst = 0;
            for (int y = 0; y < height; y++)
            {
                int srcRow = y * stride;
                for (int x = 0; x < width; x++)
                {
                    uint pixel = unchecked((uint)image.Bits[srcRow + x]);
                    rgba[dst++] = (byte)((pixel >> 16) & 0xFF);
                    rgba[dst++] = (byte)((pixel >> 8) & 0xFF);
                    rgba[dst++] = (byte)(pixel & 0xFF);
                    rgba[dst++] = (byte)(pixel >> 24);
                }
            }

            return rgba;
        }

        private static byte[] ConvertPackedArgbToRgba(ReadOnlySpan<int> pixels)
        {
            byte[] rgba = new byte[checked(pixels.Length * 4)];
            for (int i = 0, destination = 0; i < pixels.Length; i++, destination += 4)
            {
                uint pixel = unchecked((uint)pixels[i]);
                rgba[destination] = (byte)((pixel >> 16) & 0xFF);
                rgba[destination + 1] = (byte)((pixel >> 8) & 0xFF);
                rgba[destination + 2] = (byte)(pixel & 0xFF);
                rgba[destination + 3] = (byte)(pixel >> 24);
            }

            return rgba;
        }

        private static int[] ConvertRgbaToPackedArgb(ReadOnlySpan<byte> rgba, int width, int height)
        {
            int[] pixels = new int[checked(width * height)];
            int count = Math.Min(pixels.Length, rgba.Length / 4);
            for (int i = 0, source = 0; i < count; i++, source += 4)
            {
                pixels[i] = rgba[source + 3] << 24 | rgba[source] << 16 | rgba[source + 1] << 8 | rgba[source + 2];
            }

            return pixels;
        }



        private static byte Expand4(int value)
        {
            return (byte)((value << 4) | value);
        }

        private static int[] ConvertToPackedArgb(Array data, int width, int height)
        {
            int count = Math.Max(0, width) * Math.Max(0, height);
            int[] packed = new int[count];
            switch (data)
            {
                case int[] ints:
                    for (int i = 0; i < Math.Min(ints.Length, packed.Length); i++)
                    {
                        packed[i] = SwapPackedRedBlue(ints[i]);
                    }

                    break;
                case ushort[] ushorts:
                    for (int i = 0; i < Math.Min(ushorts.Length, packed.Length); i++)
                    {
                        packed[i] = ConvertRgb565ToPackedArgb(ushorts[i]);
                    }

                    break;
                case byte[] bytes:
                    for (int i = 0, src = 0; i < packed.Length && src + 3 < bytes.Length; i++, src += 4)
                    {
                        packed[i] = unchecked((int)((uint)bytes[src + 3] << 24 | (uint)bytes[src] << 16 | (uint)bytes[src + 1] << 8 | bytes[src + 2]));
                    }

                    break;
                default:
                    throw new NotSupportedException($"Unsupported texture data type: {data.GetType().FullName}");
            }

            return packed;
        }

        private static int SwapPackedRedBlue(int value)
        {
            uint packed = unchecked((uint)value);
            return unchecked((int)((packed & 0xFF00FF00U) | ((packed & 0x000000FFU) << 16) | ((packed & 0x00FF0000U) >> 16)));
        }

        private static int ConvertRgb565ToPackedArgb(ushort value)
        {
            int red = ((value >> 11) & 0x1F) * 255 / 31;
            int green = ((value >> 5) & 0x3F) * 255 / 63;
            int blue = (value & 0x1F) * 255 / 31;
            return unchecked((int)(0xFF000000 | ((uint)red << 16) | ((uint)green << 8) | (uint)blue));
        }

        private static void MarkBitsChanged(MemoryImage image)
        {
            image.BitsChanged = true;
            image.BitsChangedCount++;
            if (image is DeviceImage { NativeImageData: WebGPUTexture texture })
            {
                texture.HasRenderTargetContent = false;
            }
        }

        private static bool TryResolveMemorySource(Image image, out MemoryImage? source, out int sourceX, out int sourceY)
        {
            source = null;
            sourceX = 0;
            sourceY = 0;
            Image? current = image;
            for (int depth = 0; current != null && depth < 32; depth++)
            {
                sourceX += current.S;
                sourceY += current.T;
                if (current is MemoryImage memoryImage && memoryImage.Bits != null)
                {
                    source = memoryImage;
                    return true;
                }

                current = current.ParentImage;
            }

            return false;
        }

        private sealed class WebGPUDeviceImage : DeviceImage
        {
            private readonly WebGPUGraphicsDriver driver;
            private readonly WebGPUDeviceImage? textureOwner;
            internal bool OwnsTexture => textureOwner == null;
            public WebGPUDeviceImage(WebGPUGraphicsDriver driver, int width, int height)
            {
                this.driver = driver ?? throw new ArgumentNullException(nameof(driver));
                this.GraphicsDriver = driver;
                this.Width = width;
                this.Height = height;
                this.ActualWidth = width;
                this.ActualHeight = height;
                this.MaxS = width;
                this.MaxT = height;
            }

            internal WebGPUDeviceImage(WebGPUGraphicsDriver driver, WebGPUDeviceImage parent, int s, int t, int width, int height)
                : this(driver, width, height)
            {
                ArgumentOutOfRangeException.ThrowIfNegative(s);
                ArgumentOutOfRangeException.ThrowIfNegative(t);
                if (width <= 0 || height <= 0 || width > parent.Width - s || height > parent.Height - t)
                {
                    throw new ArgumentOutOfRangeException(nameof(width), "Texture view must fit within the parent image.");
                }

                this.textureOwner = parent.textureOwner ?? parent;
                this.RequestedSampleCount = parent.RequestedSampleCount;
                this.ActualSampleCount = parent.ActualSampleCount;
                this.S = parent.S + s;
                this.T = parent.T + t;
                this.MaxS = this.S + width;
                this.MaxT = this.T + height;
                this.ActualWidth = parent.ActualWidth;
                this.ActualHeight = parent.ActualHeight;
                this.InvScale = parent.InvScale;
                SetNativeData(parent.NativeImageData, true);
            }

            private WebGPUTexture? Texture => this.NativeImageData as WebGPUTexture;
            public override bool IsDisposed => Texture == null || Texture.IsDisposed;
            public override int TextureWidth => Texture?.Width ?? this.ActualWidth;
            public override int TextureHeight => Texture?.Height ?? this.ActualHeight;

            public override Image GetRenderSource()
            {
                return IsDisposed ? this : this.textureOwner ?? this;
            }

            protected override bool EnsureBitsForLock()
            {
                if (this.Bits != null)
                {
                    return true;
                }

                WebGPUTexture? texture = Texture;
                if (texture == null || texture.IsDisposed)
                {
                    return base.EnsureBitsForLock();
                }

                byte[] rgba = this.driver.ReadTextureData(texture);
                this.Bits = ConvertRgbaToPackedArgb(rgba, texture.Width, texture.Height);
                return true;
            }

            public override void Unlock()
            {
                WebGPUTexture? texture = Texture;
                bool upload = this.LockCount == 1 && this.Bits != null && texture != null && !texture.IsDisposed;
                base.Unlock();
                if (upload)
                {
                    this.driver.UploadMemoryTexture(this, texture!);
                }
            }

            public override void Dispose()
            {
                WebGPUTexture? texture = Texture;
                if (this.textureOwner == null && texture != null && !texture.IsDisposed)
                {
                    this.driver.DeleteTexture(texture);
                }

                this.NativeImageData = null;
                base.Dispose();
            }
        }
    }
}
