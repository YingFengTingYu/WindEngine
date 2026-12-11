using WindEngine.DirectX;
using WindEngine.DirectX11;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using D3D11Map = WindEngine.DirectX11.Map;
using DxgiFormat = WindEngine.DirectX11.Format;

namespace WindEngine
{
    internal enum D3D11PrimitiveType
    {
        Triangles,
        Lines
    }

    [Flags]
    internal enum D3D11BatchEffects
    {
        None = 0,
        MirrorVertically = 1,
        MirrorHorizontally = 2
    }

    public unsafe sealed partial class D3D11GraphicsDriver : IGraphicsDriver, Assets.IAssetTextureDriver, IMultisampleRenderTargetDriver
    {
        public RenderContext Context => RenderDevice.Context;

        private const int MaxVertices = 16384;
        private const int MaxIndices = MaxVertices * 3 / 2;
        private const int DynamicVertexCapacity = MaxVertices * 8;
        private const int DynamicIndexCapacity = MaxIndices * 8;
        private readonly IGraphicsDriverHost host;
        private readonly bool flipSwapChain;
        private readonly D3D11Vertex[] vertices = new D3D11Vertex[MaxVertices];
        private readonly ushort[] indices = new ushort[MaxIndices];
        private readonly List<D3D11Texture> ownedTextures = new();
        private readonly Dictionary<RenderEffectPass, D3D11RenderEffectShaders> renderEffectShaders = new();
        private ComPtr<ID3D11Device> device;
        private ComPtr<ID3D11DeviceContext> deviceContext;
        private ComPtr<IDXGISwapChain> swapChain;
        private ComPtr<ID3D11Texture2D> backBuffer;
        private ComPtr<ID3D11RenderTargetView> backBufferView;
        private ComPtr<ID3D11Buffer> vertexBuffer;
        private ComPtr<ID3D11Buffer> indexBuffer;
        private ComPtr<ID3D11Buffer> constantBuffer;
        private ComPtr<ID3D11VertexShader> batchVertexShader;
        private ComPtr<ID3D11PixelShader> batchPixelShader;
        private ComPtr<ID3D11InputLayout> inputLayout;
        private ComPtr<ID3D11BlendState> blendState;
        private ComPtr<ID3D11BlendState> multiplyBlendState;
        private ComPtr<ID3D11BlendState> screenBlendState;
        private ComPtr<ID3D11BlendState> sourceAlphaDestinationAlphaBlendState;
        private ComPtr<ID3D11BlendState> replaceBlendState;
        private ComPtr<ID3D11RasterizerState> rasterizerState;
        private ComPtr<ID3D11RasterizerState> scissorRasterizerState;
        private ComPtr<ID3D11SamplerState> samplerState;
        private int vertexCount;
        private int indexCount;
        private int dynamicVertexOffset;
        private int dynamicIndexOffset;
        private D3D11Texture currentTexture;
        private D3D11PrimitiveType currentPrimitiveType = D3D11PrimitiveType.Triangles;
        private int currentDrawMode;
        private bool currentAdditive;
        private bool currentScissorEnabled;
        private Rect currentScissorRect;
        private float currentOffsetX;
        private float currentOffsetY;
        private Transform2D? currentTransform;
        private ulong currentTransformStackVersion;
        private bool cachedBatchClipValid;
        private Rect cachedBatchClipSource;
        private Rect cachedBatchDeviceClip;
        private Image cachedBatchClipTarget;
        private HRenderContext currentContext = HRenderContext.Screen;
        private D3D11DeviceImage whitePixel;
        private bool disposed;
        private D3DFeatureLevel selectedFeatureLevel;
        private bool supportsBc7Textures;
        private bool commonPipelineStateBound;
        private nuint appliedVertexShader;
        private nuint appliedPixelShader;
        private bool appliedPrimitiveTopologyValid;
        private D3DPrimitiveTopology appliedPrimitiveTopology;
        private bool appliedBlendStateValid;
        private nuint appliedBlendState;
        private bool appliedScissorStateValid;
        private bool appliedScissorEnabled;
        private bool appliedMultisampleRasterizer;
        private Rect appliedScissorRect;
        private bool appliedShaderResourceValid;
        private nuint appliedShaderResource;
        private bool appliedRenderTargetValid;
        private nuint appliedRenderTarget;
        private int appliedViewportWidth;
        private int appliedViewportHeight;
        private readonly RenderConstantCache constantCache = new();
        private RenderEffectPass activeRenderEffectPass;
        private RenderEffectParameterSnapshot activeRenderEffectParameters;
        private HRenderContext activeRenderEffectContext;
        private ComPtr<ID3D11VertexShader> activeRenderEffectVertexShader;
        private ComPtr<ID3D11PixelShader> activeRenderEffectPixelShader;
        public D3D11GraphicsDriver(IGraphicsDriverHost host) : this(host, 0)
        {
        }

        // The caller keeps the CoreWindow COM reference alive through construction.
        public D3D11GraphicsDriver(IGraphicsDriverHost host, nint coreWindow, bool useWarp = false)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            this.flipSwapChain = coreWindow != 0;
            RenderDevice = new D3D11RenderDevice(this);
            try
            {
                CreateDeviceResources(coreWindow, useWarp);
                if (this.selectedFeatureLevel >= D3DFeatureLevel.Level110)
                    this.computeDevice = new D3D11ComputeDevice(this);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public RenderDevice RenderDevice { get; }
        public object NativeSpriteBatch => null;
        public object NativeGraphicsDevice => this.device;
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
        public bool SupportsRenderEffects => HasHandle(this.batchPixelShader);
        public int MaxColorTargets => 8;
        private Image[] effectTextures = [];
        internal uint EffectFeatureVersion => selectedFeatureLevel switch
        {
            D3DFeatureLevel.Level110 => 1100,
            D3DFeatureLevel.Level101 => 1010,
            _ => 1000
        };
        public string SelectedFeatureLevel => FormatFeatureLevel(this.selectedFeatureLevel);
        public bool SupportsBc7Textures => this.supportsBc7Textures;

        public void Present()
        {
            if (this.disposed || !HasHandle(this.swapChain))
            {
                return;
            }

            Flush();
            Check(this.swapChain.Present(this.host.VerticalSync ? 1u : 0u, 0));
            // DXGI unbinds back buffer 0 after presenting a flip-model swap chain.
            if (this.flipSwapChain && this.appliedRenderTarget == (nuint)this.backBufferView.Handle)
            {
                this.appliedRenderTargetValid = false;
            }
        }

        internal void InvokeOnD3D11Thread(Action action)
        {
            this.host.InvokeOnRenderThread(action);
        }

        internal T InvokeOnD3D11Thread<T>(Func<T> action)
        {
            return this.host.InvokeOnRenderThread(action);
        }

        public void OnClientSizeChanged()
        {
            if (!this.host.IsRenderThread)
            {
                InvokeOnD3D11Thread(OnClientSizeChanged);
                return;
            }

            if (this.disposed || !HasHandle(this.swapChain))
            {
                return;
            }

            int width = Math.Max(1, this.host.BackBufferWidth);
            int height = Math.Max(1, this.host.BackBufferHeight);
            if (width == 0 || height == 0)
            {
                return;
            }

            Flush();
            this.deviceContext.OMSetRenderTargets(0, (ID3D11RenderTargetView**)null, (ID3D11DepthStencilView*)null);
            this.appliedRenderTargetValid = false;
            this.appliedRenderTarget = 0;
            this.appliedViewportWidth = 0;
            this.appliedViewportHeight = 0;
            ReleaseBackBuffer();
            Check(this.swapChain.ResizeBuffers(2, (uint)width, (uint)height, DxgiFormat.FormatB8G8R8A8Unorm, 0));
            CreateBackBufferView();
        }

        private static DxgiFormat AssetFormat(string encoding) => encoding switch
        {
            "rgba8888" => DxgiFormat.FormatR8G8B8A8Unorm, "bgra8888" => DxgiFormat.FormatB8G8R8A8Unorm,
            "argb4444" => DxgiFormat.FormatB4G4R4A4Unorm,
            "rgb565" => DxgiFormat.FormatB5G6R5Unorm,
            "argb1555" => DxgiFormat.FormatB5G5R5A1Unorm,
            "bc1" => DxgiFormat.FormatBC1Unorm,
            "bc2" => DxgiFormat.FormatBC2Unorm,
            "bc6h-ufloat" => DxgiFormat.FormatBC6HUf16,
            "bc6h-sfloat" => DxgiFormat.FormatBC6HSf16,
            "bc3" => DxgiFormat.FormatBC3Unorm,
            "bc4" => DxgiFormat.FormatBC4Unorm,
            "bc5" => DxgiFormat.FormatBC5Unorm,
            "bc7" => DxgiFormat.FormatBC7Unorm,
            _ => default
        };

        public bool ConsumesUploadBeforeReturn => true;

        public bool SupportsAssetTexture(string encoding, IReadOnlyList<Assets.AssetMip> mips)
        {
            var format = AssetFormat(encoding);
            if (format == default || encoding.StartsWith("bc", StringComparison.Ordinal) &&
                (mips[0].Width % 4 != 0 || mips[0].Height % 4 != 0)) return false;
            return host.IsRenderThread ? SupportsTextureFormat(format) : InvokeOnD3D11Thread(() => SupportsTextureFormat(format));
        }

        public DeviceImage CreateAssetTexture(string encoding, IReadOnlyList<Assets.AssetMip> mips, ReadOnlyMemory<byte> data)
        {
            if (!host.IsRenderThread) return InvokeOnD3D11Thread(() => CreateAssetTexture(encoding,mips,data));
            if (mips.Count is < 1 or > 13 || !SupportsAssetTexture(encoding, mips))
                throw new NotSupportedException($"Invalid D3D11 texture format or mip chain: {encoding}.");
            var first = mips[0];
            bool compressed = encoding.StartsWith("bc", StringComparison.Ordinal);
            if (first.Width is < 1 or > 4096 || first.Height is < 1 or > 4096)
                throw new InvalidDataException("Invalid D3D11 texture dimensions.");
            SubresourceData* initial = stackalloc SubresourceData[mips.Count];
            fixed (byte* start = data.Span)
            {
                for (int i = 0; i < mips.Count; i++)
                {
                    var mip = mips[i];
                    int width = Math.Max(1, first.Width >> i), height = Math.Max(1, first.Height >> i);
                    int pitch = Assets.AssetTextureCodec.Pitch(encoding, width);
                    int rows = compressed ? (height + 3) / 4 : height;
                    if (mip.Width != width || mip.Height != height || mip.RowPitch != pitch || mip.Length != checked(rows * pitch) ||
                        mip.Offset < 0 || mip.Offset > data.Length - mip.Length)
                        throw new InvalidDataException("Invalid D3D11 texture subresource.");
                    initial[i] = new SubresourceData { PSysMem = start + mip.Offset, SysMemPitch = (uint)pitch, SysMemSlicePitch = (uint)mip.Length };
                }
                var texture = CreateTextureResource(first.Width, first.Height, AssetFormat(encoding), false, compressed, mips.Count, initial);
                try { return new D3D11DeviceImage(this, texture, true, 0, 0, first.Width, first.Height); }
                catch { texture.Dispose(); throw; }
            }
        }

        public DeviceImage CreateImage(int width, int height)
        {
            D3D11Texture texture = CreateNativeTexture(width, height, false);
            return new D3D11DeviceImage(this, texture, true, 0, 0, width, height);
        }

        public DeviceImage CreateImage(ReadOnlySpan<ushort> pixels, int width, int height, PixelFormat format)
        {
            byte[] rgba = Assets.AssetTextureUpload.ExpandPackedPixels(pixels, width, height, format);
            D3D11DeviceImage image = (D3D11DeviceImage)CreateImage(width, height);
            try
            {
                UploadTextureRgba(image.Texture, 0, 0, width, height, rgba);
                return image;
            }
            catch { image.Dispose(); throw; }
        }

        public DeviceImage CreateRenderTarget(int width, int height)
        {
            D3D11Texture texture = CreateNativeTexture(width, height, true);
            return new D3D11DeviceImage(this, texture, true, 0, 0, width, height);
        }

        public Image CreateImage(Image parent, int s, int t, int width, int height)
        {
            return new Image(parent, s, t, width, height);
        }

        public DeviceImage CreateImageFromNativeTexture(object nativeTexture, int s, int t, int width, int height)
        {
            if (nativeTexture is not D3D11Texture texture)
            {
                throw new ArgumentException("Expected a D3D11 texture.", nameof(nativeTexture));
            }

            return new D3D11DeviceImage(this, texture, false, s, t, width, height);
        }

        public DeviceImage CreateImageFromNativeRenderTarget(object nativeRenderTarget)
        {
            if (nativeRenderTarget is not D3D11Texture texture || !texture.IsRenderTarget)
            {
                throw new ArgumentException("Expected a D3D11 render target texture.", nameof(nativeRenderTarget));
            }

            return new D3D11DeviceImage(this, texture, false, 0, 0, texture.Width, texture.Height);
        }

        public DeviceImage CreateImageCopy(Image image)
        {
            if (Assets.AssetImage.TryCopy(this, image, out var assetCopy)) return assetCopy;
            D3D11Texture source = GetTexture(image);
            D3D11DeviceImage copy = (D3D11DeviceImage)CreateImage(source.Width, source.Height);
            int[] data = new int[source.Width * source.Height];
            GetImageData(image, data);
            SetImageData(copy, data);
            return copy;
        }

        public void GetImageData(Image image, int[] data)
        {
            if (Assets.AssetImage.Read(this, image, data)) return;
            D3D11Texture texture = GetTexture(image);
            byte[] rgba = ReadTextureRgba(texture);
            int pixelCount = Math.Min(data.Length, texture.Width * texture.Height);
            for (int i = 0, src = 0; i < pixelCount; i++, src += 4)
            {
                data[i] = rgba[src] | (rgba[src + 1] << 8) | (rgba[src + 2] << 16) | (rgba[src + 3] << 24);
            }
        }

        public void SetImageData(Image image, int[] data)
        {
            if (Assets.AssetImage.Write(this, image, null, data)) return;
            D3D11Texture texture = GetTexture(image);
            byte[] rgba = ConvertPackedAbgrToRgba(data, texture.Width, texture.Height);
            UploadTextureRgba(texture, 0, 0, texture.Width, texture.Height, rgba);
        }

        public void SetImageData(Image image, Rect? destination, Array data)
        {
            if (Assets.AssetImage.Write(this, image, destination, data)) return;
            D3D11Texture texture = GetTexture(image);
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
            UploadTextureRgba(texture, rect.X, rect.Y, rect.Width, rect.Height, rgba);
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
            if (rasterizerMode != RenderRasterizerMode.Scissor)
            {
                SetScissorState(false, default);
            }

            Context.SpriteBatchBegan = true;
        }

        public void EndFrame()
        {
            Flush();
            Context.SpriteBatchBegan = false;
            SetScissorState(false, default);
            ResolveMultisampleTarget();
        }

        public void SetupPrimitiveMatrices()
        {
        }

        public void SetupPrimitiveMatrices(int width, int height)
        {
        }

        public void EndDrawImageTransformed(Graphics graphics, bool startSpriteBatch)
        {
            Flush();
            if (!startSpriteBatch || graphics == null)
            {
                return;
            }

            Transform2D? transform = GetCurrentTransform();
            SetScissorState(false, default);
            BeginFrame((int)graphics.DrawMode, RenderSortMode.Deferred, RenderRasterizerMode.Default, transform);
        }

        internal D3D11Texture CreateNativeTexture(int width, int height, bool renderTarget)
        {
            if (!this.host.IsRenderThread)
            {
                return InvokeOnD3D11Thread(() => CreateNativeTexture(width, height, renderTarget));
            }

            D3D11Texture texture = CreateTextureResource(Math.Max(1, width), Math.Max(1, height), renderTarget ? DxgiFormat.FormatB8G8R8A8Unorm : DxgiFormat.FormatR8G8B8A8Unorm, renderTarget, false);
            this.ownedTextures.Add(texture);
            return texture;
        }

        internal void UploadTextureData(D3D11Texture texture, int x, int y, int width, int height, ReadOnlySpan<byte> rgba)
        {
            UploadTextureRgba(texture, x, y, width, height, rgba);
        }

        internal void UploadTextureRgba(D3D11Texture texture, int x, int y, int width, int height, ReadOnlySpan<byte> rgba)
        {
            if (texture == null || texture.IsDisposed || width <= 0 || height <= 0)
            {
                return;
            }

            int byteCount = checked(width * height * 4);
            if (rgba.Length < byteCount)
            {
                throw new ArgumentException("Texture upload buffer is smaller than the destination region.", nameof(rgba));
            }

            if (!this.host.IsRenderThread)
            {
                byte[] copy = rgba[..byteCount].ToArray();
                InvokeOnD3D11Thread(() => UploadTextureRgba(texture, x, y, width, height, copy));
                return;
            }

            if (texture.Format == DxgiFormat.FormatB8G8R8A8Unorm)
            {
                UploadTextureBytes(texture, x, y, width, height, ConvertRgbaToBgra(rgba[..byteCount], width, height), width * 4, DxgiFormat.FormatB8G8R8A8Unorm);
                return;
            }

            UploadTextureBytes(texture, x, y, width, height, rgba[..byteCount], width * 4, DxgiFormat.FormatR8G8B8A8Unorm);
        }

        internal void SetCurrentContext(HRenderContext context)
        {
            if (!this.host.IsRenderThread)
            {
                DispatchSetCurrentContext(context);
                return;
            }

            // Graphics selects its target on each draw. Vertices already queued for
            // this target can stay together until a real batch boundary.
            if (this.currentContext != context)
            {
                Flush();
                ResolveMultisampleTarget();
                this.currentContext = context;
                this.appliedRenderTargetValid = false;
            }
            this.currentTransform = GetCurrentTransform();
            this.currentTransformStackVersion = Context.TransformStackVersion;
            this.cachedBatchClipValid = false;
        }

        // Keep captured arguments in the dispatch path. These methods are called
        // for every draw target selection and clear on the render thread.
        private void DispatchSetCurrentContext(HRenderContext context) =>
            InvokeOnD3D11Thread(() => SetCurrentContext(context));

        private void DispatchClear(Color color) => InvokeOnD3D11Thread(() => Clear(color));
        private void DispatchClearRect(Rect rect) => InvokeOnD3D11Thread(() => ClearRect(rect));

        internal void Clear(Color color)
        {
            if (!this.host.IsRenderThread)
            {
                DispatchClear(color);
                return;
            }

            Flush();
            ComPtr<ID3D11RenderTargetView> target = BindRenderTarget();
            float* clearColor = stackalloc float[4]
            {
                ToFloat(color.Red),
                ToFloat(color.Green),
                ToFloat(color.Blue),
                ToFloat(color.Alpha)
            };
            this.deviceContext.ClearRenderTargetView(target, clearColor);
        }

        internal void ClearRect(Rect rect)
        {
            if (!this.host.IsRenderThread)
            {
                DispatchClearRect(rect);
                return;
            }

            if (rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            DrawClearRect(rect);
        }

        internal bool ConfigureBatch(D3D11PrimitiveType primitiveType, Image textureImage, int drawMode, Rect? clipRect, float offsetX, float offsetY)
        {
            D3D11Texture texture = textureImage == null ? null : GetTexture(textureImage);
            bool additive = drawMode == (int)DrawMode.Additive;
            // Additive is encoded in vertex alpha and uses the normal blend state.
            drawMode = additive ? (int)DrawMode.Normal : drawMode;
            bool scissorEnabled = clipRect.HasValue;
            RefreshCurrentTransform();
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
                    scissorRect = D3D11RenderDevice.GetDeviceClipRect(Context, sourceClip, this.currentContext, this.currentTransform);
                    this.cachedBatchClipValid = true;
                    this.cachedBatchClipSource = sourceClip;
                    this.cachedBatchDeviceClip = scissorRect;
                    this.cachedBatchClipTarget = target;
                }
            }

            if (this.currentPrimitiveType != primitiveType || !ReferenceEquals(this.currentTexture, texture) || this.currentDrawMode != drawMode || this.currentScissorEnabled != scissorEnabled || (scissorEnabled && this.currentScissorRect != scissorRect))
            {
                Flush();
                this.currentPrimitiveType = primitiveType;
                this.currentTexture = texture;
                this.currentDrawMode = drawMode;
                SetScissorState(scissorEnabled, scissorRect);
            }

            // These values are consumed while producing vertices, so changing them does not
            // require submitting vertices that already contain the previous values.
            this.currentAdditive = additive;
            return !scissorEnabled || !scissorRect.IsEmpty();
        }

        internal void AddQuad(Image image, FRect destination, Rect source, Color color, bool extraOffset, bool sourceOffsetsUsed, D3D11BatchEffects effects, bool additive, Transform2D? localTransform = null, Vector2 center = default)
        {
            if (image == null || source.Width <= 0 || source.Height <= 0 || destination.Width == 0.0 || destination.Height == 0.0)
            {
                return;
            }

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

            bool mirrorX = (effects & D3D11BatchEffects.MirrorHorizontally) != 0;
            bool mirrorY = (effects & D3D11BatchEffects.MirrorVertically) != 0;
            float u1 = (sx + (mirrorX ? source.Width : 0)) / image.TextureWidth * image.InvScale;
            float u2 = (sx + (mirrorX ? 0 : source.Width)) / image.TextureWidth * image.InvScale;
            float v1 = (sy + (mirrorY ? source.Height : 0)) / image.TextureHeight * image.InvScale;
            float v2 = (sy + (mirrorY ? 0 : source.Height)) / image.TextureHeight * image.InvScale;
            VertexColor vertexColor = ToVertexColor(color, additive);
            EnsureVertexCapacity(4, 6);
            int baseVertex = this.vertexCount;
            AddVertex((float)destination.X, (float)destination.Y, u1, v1, vertexColor, localTransform, center);
            AddVertex((float)(destination.X + destination.Width), (float)destination.Y, u2, v1, vertexColor, localTransform, center);
            AddVertex((float)destination.X, (float)(destination.Y + destination.Height), u1, v2, vertexColor, localTransform, center);
            AddVertex((float)(destination.X + destination.Width), (float)(destination.Y + destination.Height), u2, v2, vertexColor, localTransform, center);
            AddQuadIndices(baseVertex);
        }

        internal void AddTriVertices(Span<TriVertex> sourceVertices, int triangleCount, Color? overrideColor)
        {
            int count = Math.Min(sourceVertices.Length, triangleCount * 3);
            EnsureVertexCapacity(count, count);
            for (int i = 0; i < count; i++)
            {
                TriVertex vertex = sourceVertices[i];
                VertexColor color = vertex.Color != 0 ? ToPackedVertexColor(vertex.Color, this.currentAdditive) : ToVertexColor(overrideColor ?? Color.White, this.currentAdditive);
                int vertexIndex = this.vertexCount;
                AddVertex(vertex.X, vertex.Y, vertex.U, vertex.V, color);
                this.indices[this.indexCount++] = checked((ushort)vertexIndex);
            }
        }

        internal void AddQuadVertices(Span<TriVertex> sourceVertices, Color? overrideColor)
        {
            if (sourceVertices.Length < 4)
            {
                return;
            }

            EnsureVertexCapacity(4, 6);
            int baseVertex = this.vertexCount;
            for (int i = 0; i < 4; i++)
            {
                TriVertex vertex = sourceVertices[i];
                VertexColor color = vertex.Color != 0 ? ToPackedVertexColor(vertex.Color, this.currentAdditive) : ToVertexColor(overrideColor ?? Color.White, this.currentAdditive);
                AddVertex(vertex.X, vertex.Y, vertex.U, vertex.V, color);
            }

            AddQuadIndices(baseVertex);
        }

        internal void AddColorVertex(float x, float y, Color color)
        {
            bool indexed = this.currentPrimitiveType == D3D11PrimitiveType.Triangles;
            EnsureVertexCapacity(1, indexed ? 1 : 0);
            int vertexIndex = this.vertexCount;
            VertexColor vertexColor = ToVertexColor(color, this.currentAdditive);
            AddVertex(x, y, 0f, 0f, vertexColor);
            if (indexed)
            {
                this.indices[this.indexCount++] = checked((ushort)vertexIndex);
            }
        }

        private void AddQuadIndices(int baseVertex)
        {
            this.indices[this.indexCount++] = checked((ushort)baseVertex);
            this.indices[this.indexCount++] = checked((ushort)(baseVertex + 1));
            this.indices[this.indexCount++] = checked((ushort)(baseVertex + 2));
            this.indices[this.indexCount++] = checked((ushort)(baseVertex + 1));
            this.indices[this.indexCount++] = checked((ushort)(baseVertex + 3));
            this.indices[this.indexCount++] = checked((ushort)(baseVertex + 2));
        }

        internal D3D11DeviceImage GetWhitePixelImage()
        {
            if (this.whitePixel != null && !this.whitePixel.IsDisposed)
            {
                return this.whitePixel;
            }

            this.whitePixel = (D3D11DeviceImage)CreateImage(1, 1);
            UploadTextureRgba(this.whitePixel.Texture, 0, 0, 1, 1, new byte[] { 255, 255, 255, 255 });
            return this.whitePixel;
        }

        internal void SetRenderEffectState(RenderEffectPass pass, in RenderEffectParameterSnapshot parameters, HRenderContext context)
        {
            Flush();
            this.activeRenderEffectPass = pass;
            this.effectTextures = pass?.TextureSlots ?? [];
            this.activeRenderEffectParameters = parameters;
            this.activeRenderEffectContext = context;
            this.activeRenderEffectVertexShader = default;
            this.activeRenderEffectPixelShader = default;
            if (pass != null)
            {
                TryGetRenderEffectShaders(pass, out this.activeRenderEffectVertexShader, out this.activeRenderEffectPixelShader);
            }
        }

        internal D3D11Texture GetTexture(Image image)
        {
            Image renderSource = image?.GetRenderSource();
            if (renderSource is D3D11DeviceImage deviceImage && deviceImage.Texture != null)
            {
                return deviceImage.Texture;
            }

            if (renderSource is MemoryImage memoryImage && memoryImage.Bits != null)
            {
                // Additive blending is encoded in each vertex's alpha, so both draw modes use
                // identical texels and can share one native texture.
                MemoryImageRenderData renderData = memoryImage.GetRenderData(false);
                if (renderData.NativeData is D3D11Texture cachedTexture && !cachedTexture.IsDisposed && !renderData.IsStale)
                {
                    return cachedTexture;
                }

                D3D11Texture texture = CreateNativeTexture(memoryImage.TextureWidth, memoryImage.TextureHeight, false);
                UploadTextureRgba(texture, 0, 0, texture.Width, texture.Height, ConvertPackedArgbToRgba(memoryImage.Bits, texture.Width, texture.Height));
                renderData.NativeData = texture;
                renderData.MarkCurrent();
                return texture;
            }

            throw new ArgumentException("Expected a D3D11 device image or memory image with bits.", nameof(image));
        }

        internal void DeleteTexture(D3D11Texture texture)
        {
            if (!this.host.IsRenderThread)
            {
                InvokeOnD3D11Thread(() => DeleteTexture(texture));
                return;
            }

            if (texture == null)
            {
                return;
            }

            this.ownedTextures.Remove(texture);
            if (!this.disposed)
            {
                Flush();
            }

            if (ReferenceEquals(this.currentTexture, texture))
            {
                this.currentTexture = null;
            }

            if (!disposed && currentContext.ContainsNativeTarget(texture)) RenderDevice.SetCurrentContext(HRenderContext.Screen);
            if (this.appliedShaderResourceValid && this.appliedShaderResource == (nuint)texture.ShaderView.Handle)
            {
                UnbindShaderResource();
            }

            if (this.appliedRenderTargetValid && HasHandle(texture.RenderTargetView) && this.appliedRenderTarget == (nuint)texture.RenderTargetView.Handle)
            {
                this.deviceContext.OMSetRenderTargets(0, (ID3D11RenderTargetView**)null, (ID3D11DepthStencilView*)null);
                this.appliedRenderTargetValid = false;
                this.appliedRenderTarget = 0;
            }

            texture.ReleaseNativeResources();
        }

        private static byte[] ConvertRgb565ToRgba(ReadOnlySpan<ushort> pixels, int width, int height)
        {
            int pixelCount = checked(width * height);
            byte[] rgba = new byte[checked(pixelCount * 4)];
            int count = Math.Min(pixelCount, pixels.Length);
            for (int i = 0, dst = 0; i < count; i++, dst += 4)
            {
                WriteRgb565(rgba, dst, pixels[i]);
            }

            return rgba;
        }

        private static void Check(int result)
        {
            if (result < 0)
            {
                Marshal.ThrowExceptionForHR(result);
            }
        }

        private static D3DFeatureLevel GetMaximumFeatureLevel()
        {
            string configuredLevel = Environment.GetEnvironmentVariable("PVZ_D3D11_MAX_FEATURE_LEVEL");
            if (string.IsNullOrWhiteSpace(configuredLevel))
            {
                return D3DFeatureLevel.Level110;
            }

            string normalizedLevel = configuredLevel.Trim().Replace('.', '_').ToLowerInvariant();
            return normalizedLevel switch
            {
                "11" or "11_0" or "fl11" or "fl11_0" => D3DFeatureLevel.Level110,
                "10_1" or "fl10_1" => D3DFeatureLevel.Level101,
                "10" or "10_0" or "fl10" or "fl10_0" => D3DFeatureLevel.Level100,
                _ => throw new InvalidOperationException($"Unsupported PVZ_D3D11_MAX_FEATURE_LEVEL value '{configuredLevel}'. Use 11_0, 10_1, or 10_0.")
            };
        }

        private static string FormatFeatureLevel(D3DFeatureLevel featureLevel)
        {
            return featureLevel switch
            {
                D3DFeatureLevel.Level110 => "11.0",
                D3DFeatureLevel.Level101 => "10.1",
                D3DFeatureLevel.Level100 => "10.0",
                _ => $"0x{(uint)featureLevel:X4}"
            };
        }

        private bool SupportsTextureFormat(DxgiFormat format)
        {
            uint support = 0;
            if (this.device.CheckFormatSupport(format, ref support) < 0)
            {
                return false;
            }

            FormatSupport requiredSupport = FormatSupport.Texture2D | FormatSupport.ShaderSample;
            return ((FormatSupport)support & requiredSupport) == requiredSupport;
        }

        private static bool HasHandle<T>(ComPtr<T> value)
            where T : unmanaged
        {
            return ComInterop.HasHandle(value);
        }

        private static void DisposeIfSet<T>(ComPtr<T> value)
            where T : unmanaged
        {
            if (HasHandle(value))
            {
                ComInterop.Release(value);
            }
        }

        private void CreateDeviceResources(nint coreWindow, bool useWarp)
        {
            D3DFeatureLevel maximumFeatureLevel = GetMaximumFeatureLevel();
            D3DFeatureLevel* featureLevels = stackalloc D3DFeatureLevel[3];
            uint featureLevelCount = 0;
            if (maximumFeatureLevel >= D3DFeatureLevel.Level110)
            {
                featureLevels[featureLevelCount++] = D3DFeatureLevel.Level110;
            }

            if (maximumFeatureLevel >= D3DFeatureLevel.Level101)
            {
                featureLevels[featureLevelCount++] = D3DFeatureLevel.Level101;
            }

            featureLevels[featureLevelCount++] = D3DFeatureLevel.Level100;
            IDXGISwapChain* nativeSwapChain = null;
            ID3D11Device* nativeDevice = null;
            ID3D11DeviceContext* nativeContext = null;
            D3DFeatureLevel createdFeatureLevel = default;
            int result;
            if (coreWindow != 0)
            {
                result = D3D11CoreWindow.CreateDevice(null, useWarp ? D3DDriverType.Warp : D3DDriverType.Hardware, null, 0x20, featureLevels, featureLevelCount, D3D11Api.SdkVersion, &nativeDevice, &createdFeatureLevel, &nativeContext);
            }
            else
            {
                SwapChainDesc description = new()
                {
                    BufferDesc = new ModeDesc
                    {
                        Width = (uint)Math.Max(1, this.host.BackBufferWidth),
                        Height = (uint)Math.Max(1, this.host.BackBufferHeight),
                        RefreshRate = new Rational(0, 1),
                        Format = DxgiFormat.FormatB8G8R8A8Unorm,
                        ScanlineOrdering = ModeScanlineOrder.Unspecified,
                        Scaling = ModeScaling.Unspecified
                    },
                    SampleDesc = new SampleDesc(1, 0),
                    BufferUsage = 0x20,
                    BufferCount = 2,
                    OutputWindow = this.host.WindowHandle,
                    Windowed = true,
                    SwapEffect = SwapEffect.Discard
                };
                result = D3D11Api.GetApi().CreateDeviceAndSwapChain(null, D3DDriverType.Hardware, null, 0x20, featureLevels, featureLevelCount, D3D11Api.SdkVersion, &description, &nativeSwapChain, &nativeDevice, &createdFeatureLevel, &nativeContext);
            }

            this.swapChain.Handle = nativeSwapChain;
            this.device.Handle = nativeDevice;
            this.deviceContext.Handle = nativeContext;
            Check(result);
            if (coreWindow != 0)
            {
                this.swapChain.Handle = D3D11CoreWindow.CreateSwapChain(nativeDevice, coreWindow, BackBufferWidth, BackBufferHeight);
            }

            this.selectedFeatureLevel = createdFeatureLevel;
            this.supportsBc7Textures = SupportsTextureFormat(DxgiFormat.FormatBC7Unorm);
            Debug.Log(DebugType.Info, $"[D3D11] Created {(useWarp ? "WARP" : "hardware")} device at feature level {SelectedFeatureLevel}; shaders={(this.selectedFeatureLevel >= D3DFeatureLevel.Level110 ? "SM5" : "SM4")}; BC7={this.supportsBc7Textures}.");
            CreateBackBufferView();
            CreatePipelineResources();
            CreateDynamicBuffers();
            GetWhitePixelImage();
        }

        private void CreateBackBufferView()
        {
            this.backBuffer = this.swapChain.GetBuffer<ID3D11Texture2D>(0);
            Check(this.device.CreateRenderTargetView(this.backBuffer, (RenderTargetViewDesc*)null, ref this.backBufferView));
        }

        private void ReleaseBackBuffer()
        {
            DisposeIfSet(this.screenDepthView);
            this.screenDepthView = default;
            DisposeIfSet(this.backBufferView);
            DisposeIfSet(this.backBuffer);
            this.backBufferView = default;
            this.backBuffer = default;
        }

        private void CreatePipelineResources()
        {
            byte[] batchVsBytes;
            byte[] batchPsBytes;
            if (this.selectedFeatureLevel >= D3DFeatureLevel.Level110)
            {
                batchVsBytes = D3D11ShaderBytecode.BatchVertexShader.ToArray();
                batchPsBytes = D3D11ShaderBytecode.BatchPixelShader.ToArray();
            }
            else
            {
                batchVsBytes = D3D11ShaderBytecodeSm4.BatchVertexShader.ToArray();
                batchPsBytes = D3D11ShaderBytecodeSm4.BatchPixelShader.ToArray();
            }

            fixed (byte* batchVs = batchVsBytes)
            fixed (byte* batchPs = batchPsBytes)
            {
                Check(this.device.CreateVertexShader(batchVs, (nuint)batchVsBytes.Length, default(ComPtr<ID3D11ClassLinkage>), ref this.batchVertexShader));
                Check(this.device.CreatePixelShader(batchPs, (nuint)batchPsBytes.Length, default(ComPtr<ID3D11ClassLinkage>), ref this.batchPixelShader));
                byte* position = stackalloc byte[9]
                {
                    80,
                    79,
                    83,
                    73,
                    84,
                    73,
                    79,
                    78,
                    0
                };
                byte* texcoord = stackalloc byte[9]
                {
                    84,
                    69,
                    88,
                    67,
                    79,
                    79,
                    82,
                    68,
                    0
                };
                byte* color = stackalloc byte[6]
                {
                    67,
                    79,
                    76,
                    79,
                    82,
                    0
                };
                InputElementDesc* elements = stackalloc InputElementDesc[3]
                {
                    new InputElementDesc(position, 0, DxgiFormat.FormatR32G32Float, 0, 0, InputClassification.PerVertexData, 0),
                    new InputElementDesc(texcoord, 0, DxgiFormat.FormatR32G32Float, 0, 8, InputClassification.PerVertexData, 0),
                    new InputElementDesc(color, 0, DxgiFormat.FormatR32G32B32A32Float, 0, 16, InputClassification.PerVertexData, 0)
                };
                Check(this.device.CreateInputLayout(elements, 3, batchVs, (nuint)batchVsBytes.Length, ref this.inputLayout));
            }

            BlendDesc blendDescription = new()
            {
                AlphaToCoverageEnable = false,
                IndependentBlendEnable = false
            };
            blendDescription.RenderTarget[0] = new RenderTargetBlendDesc
            {
                BlendEnable = true,
                SrcBlend = Blend.One,
                DestBlend = Blend.InvSrcAlpha,
                BlendOp = BlendOp.Add,
                SrcBlendAlpha = Blend.One,
                DestBlendAlpha = Blend.InvSrcAlpha,
                BlendOpAlpha = BlendOp.Add,
                RenderTargetWriteMask = (byte)ColorWriteEnable.All
            };
            Check(this.device.CreateBlendState(ref blendDescription, ref this.blendState));
            blendDescription.RenderTarget[0].SrcBlend = Blend.DestColor;
            blendDescription.RenderTarget[0].DestBlend = Blend.InvSrcAlpha;
            Check(this.device.CreateBlendState(ref blendDescription, ref this.multiplyBlendState));
            blendDescription.RenderTarget[0].SrcBlend = Blend.One;
            blendDescription.RenderTarget[0].DestBlend = Blend.InvSrcColor;
            Check(this.device.CreateBlendState(ref blendDescription, ref this.screenBlendState));
            blendDescription.RenderTarget[0].BlendEnable = false;
            Check(this.device.CreateBlendState(ref blendDescription, ref this.replaceBlendState));
            blendDescription.RenderTarget[0].BlendEnable = true;
            // The pixel shader already premultiplies source RGB. Alpha still uses both original factors.
            blendDescription.RenderTarget[0].SrcBlend = Blend.One;
            blendDescription.RenderTarget[0].DestBlend = Blend.DestAlpha;
            blendDescription.RenderTarget[0].SrcBlendAlpha = Blend.SrcAlpha;
            blendDescription.RenderTarget[0].DestBlendAlpha = Blend.DestAlpha;
            Check(this.device.CreateBlendState(ref blendDescription, ref this.sourceAlphaDestinationAlphaBlendState));
            RasterizerDesc rasterizerDescription = new()
            {
                FillMode = FillMode.Solid,
                CullMode = CullMode.None,
                FrontCounterClockwise = false,
                DepthClipEnable = true,
                ScissorEnable = false
            };
            Check(this.device.CreateRasterizerState(ref rasterizerDescription, ref this.rasterizerState));
            rasterizerDescription.ScissorEnable = true;
            Check(this.device.CreateRasterizerState(ref rasterizerDescription, ref this.scissorRasterizerState));
            SamplerDesc samplerDescription = new()
            {
                Filter = Filter.MinMagMipLinear,
                AddressU = TextureAddressMode.Clamp,
                AddressV = TextureAddressMode.Clamp,
                AddressW = TextureAddressMode.Clamp,
                ComparisonFunc = ComparisonFunc.Always,
                MaxAnisotropy = 1,
                MinLOD = 0,
                MaxLOD = float.MaxValue
            };
            Check(this.device.CreateSamplerState(ref samplerDescription, ref this.samplerState));
        }

        private void CreateDynamicBuffers()
        {
            CreateDynamicBuffer((uint)(DynamicVertexCapacity * sizeof(D3D11Vertex)), BindFlag.VertexBuffer, out this.vertexBuffer);
            CreateDynamicBuffer((uint)(DynamicIndexCapacity * sizeof(ushort)), BindFlag.IndexBuffer, out this.indexBuffer);
            CreateDynamicBuffer(RenderEffectParameterSnapshot.Capacity * sizeof(float), BindFlag.ConstantBuffer, out this.constantBuffer);
            this.dynamicVertexOffset = 0;
            this.dynamicIndexOffset = 0;
        }

        private void CreateDynamicBuffer(uint byteWidth, BindFlag bindFlag, out ComPtr<ID3D11Buffer> buffer)
        {
            BufferDesc description = new()
            {
                ByteWidth = byteWidth,
                Usage = Usage.Dynamic,
                BindFlags = (uint)bindFlag,
                CPUAccessFlags = (uint)CpuAccessFlag.Write
            };
            buffer = default;
            Check(this.device.CreateBuffer(ref description, (SubresourceData*)null, ref buffer));
        }

        private D3D11Texture CreateTextureResource(int width, int height, DxgiFormat format, bool renderTarget, bool compressed, int mipCount = 1, SubresourceData* initial = null, bool resolveDestination = false, bool storage = false)
        {
            bool createRenderView = renderTarget && !resolveDestination;
            Texture2DDesc description = new()
            {
                Width = (uint)width,
                Height = (uint)height,
                MipLevels = (uint)mipCount,
                ArraySize = 1,
                Format = format,
                SampleDesc = new SampleDesc(1, 0),
                Usage = Usage.Default,
                BindFlags = (uint)(BindFlag.ShaderResource | (createRenderView ? BindFlag.RenderTarget : BindFlag.None) |
                    (storage ? BindFlag.UnorderedAccess : BindFlag.None))
            };
            ComPtr<ID3D11Texture2D> nativeTexture = default;
            ComPtr<ID3D11ShaderResourceView> shaderView = default;
            ComPtr<ID3D11RenderTargetView> renderTargetView = default;
            ComPtr<ID3D11UnorderedAccessView> storageView = default;
            try
            {
                Check(this.device.CreateTexture2D(ref description, initial, ref nativeTexture));
                Check(this.device.CreateShaderResourceView(nativeTexture, (ShaderResourceViewDesc*)null, ref shaderView));
                if (createRenderView)
                {
                    Check(this.device.CreateRenderTargetView(nativeTexture, (RenderTargetViewDesc*)null, ref renderTargetView));
                }

                if (storage)
                    Check(this.device.CreateUnorderedAccessView(nativeTexture, null, ref storageView));

                return new D3D11Texture(this, nativeTexture, shaderView, renderTargetView, width, height, renderTarget, format, compressed)
                    { StorageView = storageView };
            }
            catch
            {
                DisposeIfSet(storageView);
                DisposeIfSet(renderTargetView);
                DisposeIfSet(shaderView);
                DisposeIfSet(nativeTexture);
                throw;
            }
        }

        private void UploadTextureBytes(D3D11Texture texture, int x, int y, int width, int height, ReadOnlySpan<byte> data, int sourceRowByteCount, DxgiFormat sourceFormat, int rowCountOverride = 0)
        {
            if (HasHandle(texture.MultisampleTexture))
                throw new NotSupportedException("Draw into a multisampled scene target to change its pixels.");
            Flush();
            if (texture.Format != sourceFormat)
            {
                throw new InvalidOperationException($"D3D11 texture upload format mismatch: expected {texture.Format}, received {sourceFormat}.");
            }

            int rowCount = rowCountOverride != 0 ? rowCountOverride : texture.IsCompressed ? GetBlockRowCount(height) : height;
            int requiredByteCount = checked(sourceRowByteCount * rowCount);
            if (data.Length < requiredByteCount)
            {
                throw new ArgumentException("Texture upload buffer is smaller than the requested region.", nameof(data));
            }

            UnbindShaderResource();
            Box destination = new()
            {
                Left = (uint)x,
                Top = (uint)y,
                Front = 0,
                Right = (uint)(x + width),
                Bottom = (uint)(y + height),
                Back = 1
            };
            fixed (byte* source = data)
            {
                this.deviceContext.UpdateSubresource(texture.Texture, 0, &destination, source, (uint)sourceRowByteCount, 0);
            }
        }

        private byte[] ReadTextureRgba(D3D11Texture texture)
        {
            if (texture == null || texture.IsDisposed)
            {
                return Array.Empty<byte>();
            }

            if (!this.host.IsRenderThread)
            {
                return InvokeOnD3D11Thread(() => ReadTextureRgba(texture));
            }

            Flush();
            if (ReferenceEquals(this.pendingResolve, texture)) ResolveMultisampleTarget();
            if (texture.Format != DxgiFormat.FormatR8G8B8A8Unorm && texture.Format != DxgiFormat.FormatB8G8R8A8Unorm)
            {
                throw new NotSupportedException($"Unsupported D3D11 readback format: {texture.Format}.");
            }

            Texture2DDesc description = new()
            {
                Width = (uint)texture.Width,
                Height = (uint)texture.Height,
                MipLevels = 1,
                ArraySize = 1,
                Format = texture.Format,
                SampleDesc = new SampleDesc(1, 0),
                Usage = Usage.Staging,
                BindFlags = 0,
                CPUAccessFlags = (uint)CpuAccessFlag.Read
            };
            ComPtr<ID3D11Texture2D> staging = default;
            Check(this.device.CreateTexture2D(ref description, (SubresourceData*)null, ref staging));
            try
            {
                this.deviceContext.CopyLevelZero(staging, texture.Texture);
                MappedSubresource mapped = default;
                Check(this.deviceContext.Map(staging, 0, D3D11Map.Read, 0, ref mapped));
                try
                {
                    int rowByteCount = checked(texture.Width * 4);
                    byte[] rgba = new byte[checked(rowByteCount * texture.Height)];
                    fixed (byte* destination = rgba)
                    {
                        for (int row = 0; row < texture.Height; row++)
                        {
                            System.Buffer.MemoryCopy((byte*)mapped.PData + row * mapped.RowPitch, destination + row * rowByteCount, rowByteCount, rowByteCount);
                        }
                    }

                    return texture.Format == DxgiFormat.FormatB8G8R8A8Unorm ? ConvertBgraToRgba(rgba, texture.Width, texture.Height) : rgba;
                }
                finally
                {
                    this.deviceContext.Unmap(staging, 0);
                }
            }
            finally
            {
                DisposeIfSet(staging);
            }
        }

        private static TextureRegion GetTextureRegion(Image image, D3D11Texture texture)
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
            return new TextureRegion(sourceX / (float)texture.Width, sourceY / (float)texture.Height, image.GetWidth() * invScale / texture.Width, image.GetHeight() * invScale / texture.Height, 1.0f / texture.Width, 1.0f / texture.Height);
        }

        private void AddVertex(float x, float y, float u, float v, VertexColor color, Transform2D? localTransform = null, Vector2 center = default)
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

            if (Context?.GetTargetScales(this.currentContext) is { } scales)
            {
                x = x * scales.ScaleRatioX + scales.TranslationX;
                y = y * scales.ScaleRatioY + scales.TranslationY;
            }

            ToClipSpace(ref x, ref y);
            this.vertices[this.vertexCount++] = new D3D11Vertex(x, y, u, v, color);
        }

        private void ToClipSpace(ref float x, ref float y)
        {
            float width = Math.Max(1, GetCurrentTargetWidth());
            float height = Math.Max(1, GetCurrentTargetHeight());
            x = (2f * x / width) - 1f;
            y = 1f - (2f * y / height);
        }

        private void EnsureVertexCapacity(int requiredVertices, int requiredIndices = 0)
        {
            if (this.vertexCount + requiredVertices >= this.vertices.Length || this.indexCount + requiredIndices >= this.indices.Length)
            {
                Flush();
            }
        }

        private void Flush()
        {
            if (this.vertexCount == 0)
            {
                return;
            }

            bool lines = this.currentPrimitiveType == D3D11PrimitiveType.Lines;
            int startVertex = UploadDynamicBuffer(this.vertexBuffer, ref this.dynamicVertexOffset, DynamicVertexCapacity, this.vertices.AsSpan(0, this.vertexCount));
            int startIndex = 0;
            if (!lines)
            {
                startIndex = UploadDynamicBuffer(this.indexBuffer, ref this.dynamicIndexOffset, DynamicIndexCapacity, this.indices.AsSpan(0, this.indexCount));
            }

            BindRenderTarget();
            bool renderEffectActive = this.activeRenderEffectPass != null && this.currentContext == this.activeRenderEffectContext && HasHandle(this.activeRenderEffectVertexShader) && HasHandle(this.activeRenderEffectPixelShader);
            BindPipeline(renderEffectActive ? this.activeRenderEffectVertexShader : this.batchVertexShader, renderEffectActive ? this.activeRenderEffectPixelShader : this.batchPixelShader, lines ? D3DPrimitiveTopology.D3DPrimitiveTopologyLinelist : D3DPrimitiveTopology.D3DPrimitiveTopologyTrianglelist);
            if (renderEffectActive)
            {
                SetRenderEffectConstants(this.activeRenderEffectParameters);
            }
            else
            {
                SetConstants(this.currentTexture != null ? 1f : 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f);
            }

            D3D11Texture texture = this.currentTexture ?? GetWhitePixelImage().Texture;
            if (currentContext.ContainsNativeTarget(texture)) throw new InvalidOperationException("Cannot sample an active render attachment.");
            Image[] slots = renderEffectActive ? this.effectTextures : [];
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] == null) continue;
                if (this.currentContext.ContainsTarget(slots[i])) throw new InvalidOperationException("Cannot sample an active render attachment.");
                D3D11Texture bound = GetTexture(slots[i]);
                if (bound.Owner != this || bound.IsDisposed) throw new ArgumentException("Expected a live texture from this device.");
            }
            for (int i = 0; i < slots.Length; i++)
            {
                D3D11Texture bound = slots[i] != null ? GetTexture(slots[i]) : i == 0 ? texture : GetWhitePixelImage().Texture;
                if (i == 0) texture = bound;
                else
                {
                    this.deviceContext.PSSetShaderResources((uint)i, 1, ref bound.ShaderView);
                    this.deviceContext.PSSetSamplers((uint)i, 1, ref this.samplerState);
                }
            }
            ApplyShaderResource(texture.ShaderView);
            if (lines)
            {
                this.deviceContext.Draw((uint)this.vertexCount, (uint)startVertex);
            }
            else
            {
                this.deviceContext.DrawIndexed((uint)this.indexCount, (uint)startIndex, startVertex);
            }

            for (int i = 1; i < slots.Length; i++)
            {
                ID3D11ShaderResourceView* none = null;
                this.deviceContext.PSSetShaderResources((uint)i, 1, &none);
            }
            this.vertexCount = 0;
            this.indexCount = 0;
        }

        private int UploadDynamicBuffer<T>(ComPtr<ID3D11Buffer> buffer, ref int bufferOffset, int bufferCapacity, ReadOnlySpan<T> data)
            where T : unmanaged
        {
            if (data.IsEmpty)
            {
                return bufferOffset;
            }

            if (data.Length > bufferCapacity)
            {
                throw new ArgumentException("Dynamic buffer upload exceeds the buffer capacity.", nameof(data));
            }

            if (bufferOffset + data.Length > bufferCapacity)
            {
                bufferOffset = 0;
            }

            int startOffset = bufferOffset;
            D3D11Map mapMode = startOffset == 0 ? D3D11Map.WriteDiscard : D3D11Map.WriteNoOverwrite;
            MappedSubresource mapped = default;
            Check(this.deviceContext.Map(buffer, 0, mapMode, 0, ref mapped));
            try
            {
                fixed (T* source = data)
                {
                    nuint byteCount = (nuint)(data.Length * sizeof(T));
                    nuint availableByteCount = (nuint)((bufferCapacity - startOffset) * sizeof(T));
                    System.Buffer.MemoryCopy(source, (byte*)mapped.PData + (startOffset * sizeof(T)), availableByteCount, byteCount);
                }
            }
            finally
            {
                this.deviceContext.Unmap(buffer, 0);
            }

            bufferOffset += data.Length;
            return startOffset;
        }

        private ComPtr<ID3D11RenderTargetView> BindRenderTarget(ComPtr<ID3D11DepthStencilView> depthView = default)
        {
            ComPtr<ID3D11RenderTargetView> target;
            if (this.currentContext.IsScreen)
            {
                target = this.backBufferView;
            }
            else
            {
                D3D11Texture texture = GetTexture(this.currentContext.Image);
                if (!texture.IsRenderTarget || !HasHandle(texture.RenderTargetView))
                {
                    throw new InvalidOperationException("The current D3D11 image is not a render target.");
                }

                target = texture.RenderTargetView;
                if (HasHandle(texture.MultisampleTexture)) this.pendingResolve = texture;
            }

            nuint targetAddress = (nuint)target.Handle;
            if (!this.appliedRenderTargetValid || this.appliedRenderTarget != targetAddress || this.appliedDepthView != (nuint)depthView.Handle)
            {
                UnbindShaderResource();
                int count = this.currentContext.TargetCount;
                ID3D11RenderTargetView** views = stackalloc ID3D11RenderTargetView*[count];
                views[0] = target.Handle;
                for (int slot = 1; slot < count; slot++)
                {
                    D3D11Texture attachment = GetTexture(this.currentContext.GetTarget(slot));
                    if (attachment.Owner != this || !attachment.IsRenderTarget || !HasHandle(attachment.RenderTargetView))
                        throw new ArgumentException("Expected a live render target owned by this device.");
                    views[slot] = attachment.RenderTargetView.Handle;
                }
                this.deviceContext.OMSetRenderTargets((uint)count, views, depthView.Handle);
                this.appliedRenderTargetValid = true;
                this.appliedRenderTarget = targetAddress;
                this.appliedDepthView = (nuint)depthView.Handle;
            }

            int viewportWidth = Math.Max(1, GetCurrentTargetWidth());
            int viewportHeight = Math.Max(1, GetCurrentTargetHeight());
            if (this.appliedViewportWidth != viewportWidth || this.appliedViewportHeight != viewportHeight)
            {
                Viewport viewport = new()
                {
                    TopLeftX = 0,
                    TopLeftY = 0,
                    Width = viewportWidth,
                    Height = viewportHeight,
                    MinDepth = 0,
                    MaxDepth = 1
                };
                this.deviceContext.RSSetViewports(1, ref viewport);
                this.appliedViewportWidth = viewportWidth;
                this.appliedViewportHeight = viewportHeight;
            }

            return target;
        }

        private void BindPipeline(ComPtr<ID3D11VertexShader> vertexShader, ComPtr<ID3D11PixelShader> pixelShader, D3DPrimitiveTopology topology)
        {
            if (!this.commonPipelineStateBound)
            {
                this.boundMesh = null;
                uint stride = (uint)sizeof(D3D11Vertex);
                uint offset = 0;
                this.deviceContext.IASetInputLayout(this.inputLayout);
                this.deviceContext.IASetVertexBuffers(0, 1, ref this.vertexBuffer, ref stride, ref offset);
                this.deviceContext.IASetIndexBuffer(this.indexBuffer, DxgiFormat.FormatR16Uint, 0);
                this.deviceContext.VSSetConstantBuffers(0, 1, ref this.constantBuffer);
                this.deviceContext.PSSetConstantBuffers(0, 1, ref this.constantBuffer);
                this.deviceContext.PSSetSamplers(0, 1, ref this.samplerState);
                this.commonPipelineStateBound = true;
            }

            nuint vertexShaderAddress = (nuint)vertexShader.Handle;
            if (this.appliedVertexShader != vertexShaderAddress)
            {
                this.deviceContext.VSSetShader(vertexShader.Handle, null, 0);
                this.appliedVertexShader = vertexShaderAddress;
            }

            nuint pixelShaderAddress = (nuint)pixelShader.Handle;
            if (this.appliedPixelShader != pixelShaderAddress)
            {
                this.deviceContext.PSSetShader(pixelShader.Handle, null, 0);
                this.appliedPixelShader = pixelShaderAddress;
            }

            if (!this.appliedPrimitiveTopologyValid || this.appliedPrimitiveTopology != topology)
            {
                this.deviceContext.IASetPrimitiveTopology(topology);
                this.appliedPrimitiveTopology = topology;
                this.appliedPrimitiveTopologyValid = true;
            }

            ApplyBlendState(this.currentDrawMode switch
            {
                (int)DrawMode.Multiply => this.multiplyBlendState,
                (int)DrawMode.Screen => this.screenBlendState,
                (int)DrawMode.SourceAlphaDestinationAlpha => this.sourceAlphaDestinationAlphaBlendState,
                _ => this.blendState
            });
            ApplyScissor(this.currentScissorEnabled, this.currentScissorRect);
        }

        private void ApplyBlendState(ComPtr<ID3D11BlendState> state)
        {
            nuint stateAddress = (nuint)state.Handle;
            if (this.appliedBlendStateValid && this.appliedBlendState == stateAddress)
            {
                return;
            }

            this.deviceContext.OMSetBlendState(state, (float*)null, uint.MaxValue);
            this.appliedBlendStateValid = true;
            this.appliedBlendState = stateAddress;
        }

        private void ApplyShaderResource(ComPtr<ID3D11ShaderResourceView> shaderResource)
        {
            nuint resourceAddress = (nuint)shaderResource.Handle;
            if (this.appliedShaderResourceValid && this.appliedShaderResource == resourceAddress)
            {
                return;
            }

            this.deviceContext.PSSetShaderResources(0, 1, ref shaderResource);
            this.appliedShaderResourceValid = true;
            this.appliedShaderResource = resourceAddress;
        }

        private void UnbindShaderResource()
        {
            if (this.appliedShaderResourceValid && this.appliedShaderResource == 0)
            {
                return;
            }

            ID3D11ShaderResourceView* noView = null;
            this.deviceContext.PSSetShaderResources(0, 1, &noView);
            this.appliedShaderResourceValid = true;
            this.appliedShaderResource = 0;
        }

        private void SetScissorState(bool enabled, Rect rect)
        {
            if (this.currentScissorEnabled == enabled && (!enabled || this.currentScissorRect == rect))
            {
                return;
            }

            Flush();
            this.currentScissorEnabled = enabled;
            this.currentScissorRect = rect;
            ApplyScissor(enabled, rect);
        }

        private void ApplyScissor(bool enabled, Rect rect)
        {
            bool multisample = this.pendingResolve != null;
            if (this.appliedScissorStateValid && this.appliedMultisampleRasterizer == multisample &&
                this.appliedScissorEnabled == enabled && (!enabled || this.appliedScissorRect == rect))
            {
                return;
            }

            this.deviceContext.RSSetState(multisample
                ? enabled ? this.multisampleScissorRasterizer : this.multisampleRasterizer
                : enabled ? this.scissorRasterizerState : this.rasterizerState);
            if (enabled)
            {
                Box2D<int> scissor = ToBox2D(rect);
                this.deviceContext.RSSetScissorRects(1, ref scissor);
            }

            this.appliedScissorStateValid = true;
            this.appliedMultisampleRasterizer = multisample;
            this.appliedScissorEnabled = enabled;
            this.appliedScissorRect = rect;
        }

        private int GetCurrentTargetWidth()
        {
            if (this.currentContext.IsScreen)
            {
                return Math.Max(1, this.host.BackBufferWidth);
            }

            return Math.Max(1, this.currentContext.Image?.Width ?? this.host.BackBufferWidth);
        }

        private int GetCurrentTargetHeight()
        {
            if (this.currentContext.IsScreen)
            {
                return Math.Max(1, this.host.BackBufferHeight);
            }

            return Math.Max(1, this.currentContext.Image?.Height ?? this.host.BackBufferHeight);
        }

        private Transform2D? GetCurrentTransform()
        {
            if (Context.GetTargetScales(this.currentContext) == null)
            {
                return null;
            }

            return Context.TransformStack.Count > 0 ? Context.TransformStack.Peek() : null;
        }

        private void RefreshCurrentTransform()
        {
            ulong version = Context.TransformStackVersion;
            if (this.currentTransformStackVersion == version)
            {
                return;
            }

            this.currentTransform = GetCurrentTransform();
            this.currentTransformStackVersion = version;
            this.cachedBatchClipValid = false;
        }

        private void SetConstants(float c0x, float c0y, float c0z, float c0w, float c1x, float c1y, float c1z, float c1w, float c2x, float c2y, float c2z, float c2w)
        {
            float* constants = stackalloc float[12]
            {
                c0x,
                c0y,
                c0z,
                c0w,
                c1x,
                c1y,
                c1z,
                c1w,
                c2x,
                c2y,
                c2z,
                c2w
            };
            if (!this.constantCache.Update(new ReadOnlySpan<float>(constants, 12)))
            {
                return;
            }

            MappedSubresource mapped = default;
            Check(this.deviceContext.Map(this.constantBuffer, 0, D3D11Map.WriteDiscard, 0, ref mapped));
            try
            {
                System.Buffer.MemoryCopy(constants, mapped.PData, 48, 48);
            }
            finally
            {
                this.deviceContext.Unmap(this.constantBuffer, 0);
            }
        }

        private void SetRenderEffectConstants(in RenderEffectParameterSnapshot values)
        {
            if (!this.constantCache.Update(values))
            {
                return;
            }

            MappedSubresource mapped = default;
            Check(this.deviceContext.Map(this.constantBuffer, 0, D3D11Map.WriteDiscard, 0, ref mapped));
            try
            {
                float* destination = (float*)mapped.PData;
                for (int i = 0; i < RenderEffectParameterSnapshot.Capacity; i++)
                {
                    destination[i] = values[i];
                }
            }
            finally
            {
                this.deviceContext.Unmap(this.constantBuffer, 0);
            }
        }

        private bool TryGetRenderEffectShaders(RenderEffectPass pass, out ComPtr<ID3D11VertexShader> vertexShader, out ComPtr<ID3D11PixelShader> pixelShader)
        {
            if (this.renderEffectShaders.TryGetValue(pass, out D3D11RenderEffectShaders cached))
            {
                vertexShader = cached.VertexShader;
                pixelShader = cached.PixelShader;
                return true;
            }

            WindFxShader vertexDefinition = pass.VertexShader;
            WindFxShader pixelDefinition = pass.PixelShader;
            if (!IsD3D11RenderEffectShader(vertexDefinition, WindFxShaderStage.Vertex) || !IsD3D11RenderEffectShader(pixelDefinition, WindFxShaderStage.Fragment))
            {
                vertexShader = default;
                pixelShader = default;
                return false;
            }

            ComPtr<ID3D11VertexShader> createdVertexShader = default;
            ComPtr<ID3D11PixelShader> createdPixelShader = default;
            try
            {
                ReadOnlySpan<byte> vertexBytes = vertexDefinition.Data.Span;
                ReadOnlySpan<byte> pixelBytes = pixelDefinition.Data.Span;
                fixed (byte* vertexPointer = vertexBytes)
                fixed (byte* pixelPointer = pixelBytes)
                {
                    Check(this.device.CreateVertexShader(vertexPointer, (nuint)vertexBytes.Length, default(ComPtr<ID3D11ClassLinkage>), ref createdVertexShader));
                    Check(this.device.CreatePixelShader(pixelPointer, (nuint)pixelBytes.Length, default(ComPtr<ID3D11ClassLinkage>), ref createdPixelShader));
                }

                D3D11RenderEffectShaders created = new(createdVertexShader, createdPixelShader);
                this.renderEffectShaders.Add(pass, created);
                vertexShader = created.VertexShader;
                pixelShader = created.PixelShader;
                return true;
            }
            catch (Exception exception)
            {
                DisposeIfSet(createdPixelShader);
                DisposeIfSet(createdVertexShader);
                Debug.Log(DebugType.Warn, $"[D3D11] Failed to create render-effect shaders for pass '{pass.Definition.Name}': {exception.Message}");
                vertexShader = default;
                pixelShader = default;
                return false;
            }
        }

        private static bool IsD3D11RenderEffectShader(WindFxShader shader, WindFxShaderStage stage)
        {
            return shader != null && shader.Stage == stage && shader.CodeKind == WindFxShaderCodeKind.Binary && string.Equals(shader.Backend, "d3d11", StringComparison.OrdinalIgnoreCase) && string.Equals(shader.Format, "dxbc", StringComparison.OrdinalIgnoreCase);
        }

        private void DrawClearRect(Rect rect)
        {
            Flush();
            float left = rect.X;
            float top = rect.Y;
            float right = rect.X + rect.Width;
            float bottom = rect.Y + rect.Height;
            ToClipSpace(ref left, ref top);
            ToClipSpace(ref right, ref bottom);
            VertexColor transparent = new(0f, 0f, 0f, 0f);
            ReadOnlySpan<D3D11Vertex> clearVertices = stackalloc D3D11Vertex[] {new(left, top, 0f, 0f, transparent), new(right, top, 0f, 0f, transparent), new(left, bottom, 0f, 0f, transparent), new(right, bottom, 0f, 0f, transparent) };
            ReadOnlySpan<ushort> clearIndices = [0, 1, 2, 2, 1, 3];
            int startVertex = UploadDynamicBuffer(this.vertexBuffer, ref this.dynamicVertexOffset, DynamicVertexCapacity, clearVertices);
            int startIndex = UploadDynamicBuffer(this.indexBuffer, ref this.dynamicIndexOffset, DynamicIndexCapacity, clearIndices);
            BindRenderTarget();
            BindPipeline(this.batchVertexShader, this.batchPixelShader, D3DPrimitiveTopology.D3DPrimitiveTopologyTrianglelist);
            ApplyScissor(false, default);
            ApplyBlendState(this.replaceBlendState);
            SetConstants(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f);
            D3D11Texture white = GetWhitePixelImage().Texture;
            ApplyShaderResource(white.ShaderView);
            this.deviceContext.DrawIndexed(6, (uint)startIndex, startVertex);
            ApplyScissor(this.currentScissorEnabled, this.currentScissorRect);
        }

        private static Box2D<int> ToBox2D(Rect rect)
        {
            return new Box2D<int>(rect.X, rect.Y, Math.Max(rect.X, rect.X + rect.Width), Math.Max(rect.Y, rect.Y + rect.Height));
        }

        private static VertexColor ToVertexColor(Color color, bool additive)
        {
            float alpha = ToFloat(color.Alpha);
            float red = ToFloat(color.Red);
            float green = ToFloat(color.Green);
            float blue = ToFloat(color.Blue);
            if (color.Alpha != 255)
            {
                red *= alpha;
                green *= alpha;
                blue *= alpha;
            }

            return new VertexColor(red, green, blue, additive ? 0f : alpha);
        }

        private static VertexColor ToPackedVertexColor(uint packedColor, bool additive)
        {
            float alpha = ToFloat((int)(packedColor >> 24));
            float red = ToFloat((int)((packedColor >> 16) & 0xFF));
            float green = ToFloat((int)((packedColor >> 8) & 0xFF));
            float blue = ToFloat((int)(packedColor & 0xFF));
            if ((packedColor >> 24) != 255)
            {
                red *= alpha;
                green *= alpha;
                blue *= alpha;
            }

            return new VertexColor(red, green, blue, additive ? 0f : alpha);
        }

        private static float ToFloat(int value)
        {
            return Math.Clamp(value, 0, 255) / 255f;
        }

        private static int Align(int value, int alignment)
        {
            return checked((value + alignment - 1) / alignment * alignment);
        }

        private static int GetBlockRowCount(int height)
        {
            return Math.Max(1, (height + 3) / 4);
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

        private static byte[] ConvertBgraToRgba(ReadOnlySpan<byte> data, int width, int height)
        {
            int byteCount = checked(width * height * 4);
            byte[] rgba = new byte[byteCount];
            int count = Math.Min(byteCount, data.Length);
            for (int src = 0; src + 3 < count; src += 4)
            {
                rgba[src] = data[src + 2];
                rgba[src + 1] = data[src + 1];
                rgba[src + 2] = data[src];
                rgba[src + 3] = data[src + 3];
            }

            return rgba;
        }

        private static byte[] ConvertRgbaToBgra(ReadOnlySpan<byte> data, int width, int height)
        {
            int byteCount = checked(width * height * 4);
            byte[] bgra = new byte[byteCount];
            int count = Math.Min(byteCount, data.Length);
            for (int src = 0; src + 3 < count; src += 4)
            {
                bgra[src] = data[src + 2];
                bgra[src + 1] = data[src + 1];
                bgra[src + 2] = data[src];
                bgra[src + 3] = data[src + 3];
            }

            return bgra;
        }



        private static byte[] ConvertRgb565ToRgba(ReadOnlySpan<byte> data, int width, int height, int sourceRowByteCount)
        {
            byte[] rgba = new byte[checked(width * height * 4)];
            for (int row = 0; row < height; row++)
            {
                int sourceRow = checked(row * sourceRowByteCount);
                int destinationRow = checked(row * width * 4);
                for (int column = 0; column < width; column++)
                {
                    int sourceIndex = sourceRow + column * 2;
                    ushort value = (ushort)(data[sourceIndex] | (data[sourceIndex + 1] << 8));
                    WriteRgb565(rgba, destinationRow + column * 4, value);
                }
            }

            return rgba;
        }

        private static void WriteRgb565(byte[] rgba, int dst, ushort value)
        {
            rgba[dst] = (byte)(((value >> 11) & 0x1F) * 255 / 31);
            rgba[dst + 1] = (byte)(((value >> 5) & 0x3F) * 255 / 63);
            rgba[dst + 2] = (byte)((value & 0x1F) * 255 / 31);
            rgba[dst + 3] = 255;
        }


        private static byte[] ConvertRgba5551ToRgba(ReadOnlySpan<byte> data, int width, int height, int sourceRowByteCount)
        {
            byte[] rgba = new byte[checked(width * height * 4)];
            for (int row = 0; row < height; row++)
            {
                int sourceRow = checked(row * sourceRowByteCount);
                int destinationRow = checked(row * width * 4);
                for (int column = 0; column < width; column++)
                {
                    int sourceIndex = sourceRow + column * 2;
                    int destinationIndex = destinationRow + column * 4;
                    ushort value = (ushort)(data[sourceIndex] | (data[sourceIndex + 1] << 8));
                    rgba[destinationIndex] = Expand5((value >> 11) & 0x1F);
                    rgba[destinationIndex + 1] = Expand5((value >> 6) & 0x1F);
                    rgba[destinationIndex + 2] = Expand5((value >> 1) & 0x1F);
                    rgba[destinationIndex + 3] = (value & 1) != 0 ? (byte)255 : (byte)0;
                }
            }

            return rgba;
        }

        private static byte[] ConvertRgba4444ToRgba(ReadOnlySpan<byte> data, int width, int height, int sourceRowByteCount)
        {
            byte[] rgba = new byte[checked(width * height * 4)];
            for (int row = 0; row < height; row++)
            {
                int sourceRow = checked(row * sourceRowByteCount);
                int destinationRow = checked(row * width * 4);
                for (int column = 0; column < width; column++)
                {
                    int sourceIndex = sourceRow + column * 2;
                    ushort value = (ushort)(data[sourceIndex] | (data[sourceIndex + 1] << 8));
                    WriteRgba4444(rgba, destinationRow + column * 4, value);
                }
            }

            return rgba;
        }

        private static byte[] ConvertRgba5551ToB5G5R5A1(ReadOnlySpan<byte> data, int width, int height, int sourceRowByteCount)
        {
            int destinationRowByteCount = checked(width * 2);
            byte[] converted = new byte[checked(destinationRowByteCount * height)];
            for (int row = 0; row < height; row++)
            {
                int sourceRow = checked(row * sourceRowByteCount);
                int destinationRow = checked(row * destinationRowByteCount);
                for (int column = 0; column < width; column++)
                {
                    int sourceIndex = sourceRow + column * 2;
                    int destinationIndex = destinationRow + column * 2;
                    ushort value = (ushort)(data[sourceIndex] | (data[sourceIndex + 1] << 8));
                    uint red = (uint)((value >> 11) & 0x1F);
                    uint green = (uint)((value >> 6) & 0x1F);
                    uint blue = (uint)((value >> 1) & 0x1F);
                    uint alpha = (uint)(value & 1);
                    ushort destination = (ushort)((alpha << 15) | (red << 10) | (green << 5) | blue);
                    converted[destinationIndex] = (byte)destination;
                    converted[destinationIndex + 1] = (byte)(destination >> 8);
                }
            }

            return converted;
        }

        private static void WriteRgba4444(byte[] rgba, int dst, ushort value)
        {
            rgba[dst] = Expand4((value >> 12) & 0xF);
            rgba[dst + 1] = Expand4((value >> 8) & 0xF);
            rgba[dst + 2] = Expand4((value >> 4) & 0xF);
            rgba[dst + 3] = Expand4(value & 0xF);
        }

        private static byte Expand4(int value)
        {
            return (byte)((value << 4) | value);
        }

        private static byte Expand5(int value)
        {
            return (byte)(value * 255 / 31);
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            if (HasHandle(this.deviceContext))
            {
                Flush();
                this.deviceContext.ClearState();
                this.deviceContext.Flush();
            }

            this.disposed = true;
            this.computeDevice?.DisposeResources();
            this.whitePixel?.Dispose();
            foreach (D3D11Texture texture in this.ownedTextures.ToArray())
            {
                texture.ReleaseNativeResources();
            }

            this.ownedTextures.Clear();
            DisposeMeshResources();
            DisposeIfSet(this.samplerState);
            DisposeIfSet(this.scissorRasterizerState);
            DisposeIfSet(this.rasterizerState);
            DisposeIfSet(this.multisampleScissorRasterizer);
            DisposeIfSet(this.multisampleRasterizer);
            DisposeIfSet(this.replaceBlendState);
            DisposeIfSet(this.sourceAlphaDestinationAlphaBlendState);
            DisposeIfSet(this.screenBlendState);
            DisposeIfSet(this.multiplyBlendState);
            DisposeIfSet(this.blendState);
            DisposeIfSet(this.inputLayout);
            DisposeIfSet(this.batchPixelShader);
            DisposeIfSet(this.batchVertexShader);
            foreach (D3D11RenderEffectShaders shaders in this.renderEffectShaders.Values)
            {
                DisposeIfSet(shaders.PixelShader);
                DisposeIfSet(shaders.VertexShader);
            }

            this.renderEffectShaders.Clear();
            DisposeIfSet(this.constantBuffer);
            DisposeIfSet(this.vertexBuffer);
            DisposeIfSet(this.indexBuffer);
            ReleaseBackBuffer();
            DisposeIfSet(this.swapChain);
            DisposeIfSet(this.deviceContext);
            DisposeIfSet(this.device);
        }

        [StructLayout(LayoutKind.Sequential)]
        private readonly struct D3D11Vertex
        {
            public readonly float X;
            public readonly float Y;
            public readonly float U;
            public readonly float V;
            public readonly float R;
            public readonly float G;
            public readonly float B;
            public readonly float A;
            public D3D11Vertex(float x, float y, float u, float v, VertexColor color)
            {
                this.X = x;
                this.Y = y;
                this.U = u;
                this.V = v;
                this.R = color.R;
                this.G = color.G;
                this.B = color.B;
                this.A = color.A;
            }
        }

        private readonly record struct VertexColor(float R, float G, float B, float A);
        private readonly record struct D3D11RenderEffectShaders(ComPtr<ID3D11VertexShader> VertexShader, ComPtr<ID3D11PixelShader> PixelShader);
        private readonly record struct TextureRegion(float OffsetX, float OffsetY, float ScaleX, float ScaleY, float TexelX, float TexelY);

        internal sealed class D3D11Texture : IDisposable
        {
            private readonly D3D11GraphicsDriver driver;
            private bool disposed;
            public D3D11Texture(D3D11GraphicsDriver driver, ComPtr<ID3D11Texture2D> texture, ComPtr<ID3D11ShaderResourceView> shaderView, ComPtr<ID3D11RenderTargetView> renderTargetView, int width, int height, bool isRenderTarget, DxgiFormat format, bool isCompressed)
            {
                this.driver = driver;
                this.Texture = texture;
                this.ShaderView = shaderView;
                this.RenderTargetView = renderTargetView;
                Width = width;
                Height = height;
                IsRenderTarget = isRenderTarget;
                Format = format;
                IsCompressed = isCompressed;
            }

            public ComPtr<ID3D11Texture2D> Texture;
            public ComPtr<ID3D11Texture2D> MultisampleTexture;
            public ComPtr<ID3D11ShaderResourceView> ShaderView;
            public ComPtr<ID3D11UnorderedAccessView> StorageView;
            public ComPtr<ID3D11RenderTargetView> RenderTargetView;
            public ComPtr<ID3D11DepthStencilView> DepthView;
            public int Width { get; }
            public int Height { get; }
            public bool IsRenderTarget { get; }
            public DxgiFormat Format { get; }
            public bool IsCompressed { get; }
            public bool IsDisposed => this.disposed || !D3D11GraphicsDriver.HasHandle(this.Texture);
            public D3D11GraphicsDriver Owner => this.driver;

            public void Dispose()
            {
                if (this.disposed)
                {
                    return;
                }

                this.disposed = true;
                this.driver.DeleteTexture(this);
            }

            internal void ReleaseNativeResources()
            {
                DisposeIfSet(this.DepthView);
                this.DepthView = default;
                DisposeIfSet(this.RenderTargetView);
                DisposeIfSet(this.MultisampleTexture);
                DisposeIfSet(this.ShaderView);
                DisposeIfSet(this.StorageView);
                DisposeIfSet(this.Texture);
                this.RenderTargetView = default;
                this.MultisampleTexture = default;
                this.ShaderView = default;
                this.StorageView = default;
                this.Texture = default;
            }
        }

        internal sealed class D3D11DeviceImage : DeviceImage
        {
            private readonly D3D11GraphicsDriver driver;
            private readonly bool ownsTexture;
            public D3D11DeviceImage(D3D11GraphicsDriver driver, D3D11Texture texture, bool ownsTexture, int s, int t, int width, int height) : base(width, height)
            {
                this.driver = driver ?? throw new ArgumentNullException(nameof(driver));
                Texture = texture ?? throw new ArgumentNullException(nameof(texture));
                this.ownsTexture = ownsTexture;
                this.GraphicsDriver = driver;
                if (HasHandle(texture.MultisampleTexture))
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

            public D3D11Texture Texture { get; private set; }
            internal bool OwnsTexture => this.ownsTexture;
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

                byte[] rgba = this.driver.ReadTextureRgba(Texture);
                this.Bits = new int[Texture.Width * Texture.Height];
                int count = Math.Min(this.Bits.Length, rgba.Length / 4);
                for (int i = 0, src = 0; i < count; i++, src += 4)
                {
                    this.Bits[i] = (rgba[src + 3] << 24) | (rgba[src] << 16) | (rgba[src + 1] << 8) | rgba[src + 2];
                }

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
                this.driver.UploadTextureRgba(Texture, 0, 0, Texture.Width, Texture.Height, rgba);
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
