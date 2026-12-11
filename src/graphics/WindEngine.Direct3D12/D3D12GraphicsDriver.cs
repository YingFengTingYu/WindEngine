using WindEngine.DirectX;
using WindEngine.DirectX12;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Runtime.CompilerServices;
using D3D12Range = WindEngine.DirectX12.Range;
using DxgiFormat = WindEngine.DirectX12.Format;

namespace WindEngine
{
    internal enum D3D12PrimitiveType
    {
        Triangles,
        Lines
    }

    [Flags]
    internal enum D3D12BatchEffects
    {
        None = 0,
        MirrorVertically = 1,
        MirrorHorizontally = 2
    }

    public unsafe sealed partial class D3D12GraphicsDriver : IGraphicsDriver, Assets.IAssetTextureDriver, IMultisampleRenderTargetDriver
    {
        public int MaxColorTargets => 8;
        public RenderContext Context => RenderDevice.Context;

        private const int FrameCount = 2;
        private const int MaxVertices = 16384;
        private const int MaxIndices = MaxVertices * 3 / 2;
        private const int QueuedVertexCapacity = MaxVertices * 64;
        private const int FrameVertexCapacity = QueuedVertexCapacity / FrameCount;
        private const int QueuedIndexCapacity = MaxIndices * 64;
        private const int FrameIndexCapacity = QueuedIndexCapacity / FrameCount;
        private const int ShaderVisibleSrvCapacity = 8192;
        private const int RtvCapacity = 1024;
        private const int TextureDataPitchAlignment = 256;
        private const int TextureDataPlacementAlignment = 512;
        private const int TextureUploadBufferSize = 16 * 1024 * 1024;
        private const int FrameTextureUploadBufferSize = TextureUploadBufferSize / FrameCount;
        private const int RenderEffectConstantBufferStride = 256;
        private const int FrameRenderEffectConstantBufferSize = 4 * 1024 * 1024;
        private const int RenderEffectConstantBufferSize = FrameRenderEffectConstantBufferSize * FrameCount;
        private const uint DescriptorRangeOffsetAppend = uint.MaxValue;
        private const uint DefaultShader4ComponentMapping = 5768;
        private const uint ResourceBarrierAllSubresources = uint.MaxValue;
        private const uint DxgiMwaNoAltEnter = 2;
        private readonly IGraphicsDriverHost host;
        private readonly D3D12Api d3d12 = D3D12Api.GetApi();
        private readonly DxgiApi dxgi = DxgiApi.GetApi();
        private readonly D3D12Vertex[] vertices = new D3D12Vertex[MaxVertices];
        private readonly ushort[] indices = new ushort[MaxIndices];
        private readonly List<D3D12Texture> ownedTextures = new();
        private readonly Dictionary<(RenderEffectPass Pass, DrawMode Mode, int Targets, uint Samples), D3D12RenderEffectPipeline> renderEffectPipelines = new();
        private ComPtr<IDXGIFactory4> factory;
        private ComPtr<ID3D12Device> device;
        private ComPtr<ID3D12CommandQueue> commandQueue;
        private ComPtr<IDXGISwapChain3> swapChain;
        private readonly ComPtr<ID3D12Resource>[] backBuffers = new ComPtr<ID3D12Resource>[FrameCount];
        private readonly ResourceStates[] backBufferStates = new ResourceStates[FrameCount];
        private readonly CpuDescriptorHandle[] backBufferRtvs = new CpuDescriptorHandle[FrameCount];
        private ComPtr<ID3D12DescriptorHeap> rtvHeap;
        private ComPtr<ID3D12DescriptorHeap> srvHeap;
        private int rtvDescriptorSize;
        private int srvDescriptorSize;
        // Reuse the first RTV slots when resizing the swap chain.
        private int nextRtvIndex = FrameCount;
        private int nextSrvIndex;
        private readonly Stack<int> freeSrv = new(), freeRtv = new();
        private readonly ComPtr<ID3D12CommandAllocator>[] commandAllocators = new ComPtr<ID3D12CommandAllocator>[FrameCount];
        private ComPtr<ID3D12GraphicsCommandList> commandList;
        private bool commandListOpen;
        private ComPtr<ID3D12Fence> fence;
        private AutoResetEvent fenceEvent;
        private ulong fenceValue;
        private readonly ulong[] frameFenceValues = new ulong[FrameCount];
        private int frameIndex;
        private ComPtr<ID3D12RootSignature> rootSignature;
        private ComPtr<ID3D12PipelineState> batchTrianglePipelineState;
        private ComPtr<ID3D12PipelineState> batchLinePipelineState;
        private ComPtr<ID3D12PipelineState> multiplyTrianglePipelineState;
        private ComPtr<ID3D12PipelineState> multiplyLinePipelineState;
        private ComPtr<ID3D12PipelineState> screenTrianglePipelineState;
        private ComPtr<ID3D12PipelineState> screenLinePipelineState;
        private ComPtr<ID3D12PipelineState> sourceAlphaDestinationAlphaTrianglePipelineState;
        private ComPtr<ID3D12PipelineState> sourceAlphaDestinationAlphaLinePipelineState;
        private ComPtr<ID3D12Resource> vertexBuffer;
        private void* mappedVertexBuffer;
        private VertexBufferView vertexBufferView;
        private ComPtr<ID3D12Resource> indexBuffer;
        private void* mappedIndexBuffer;
        private IndexBufferView indexBufferView;
        private struct UploadPage
        {
            internal ComPtr<ID3D12Resource> Resource;
            internal byte* Data;
            internal int Capacity;
        }
        private readonly UploadPage[] uploadPages = new UploadPage[FrameCount];
        private int uploadOffset;
        private ulong commandListGeneration;
        private ComPtr<ID3D12Resource> renderEffectConstantBuffer;
        private byte* mappedRenderEffectConstantBuffer;
        private int renderEffectConstantBufferOffset;
        private readonly RenderConstantCache constantCache = new();
        private int frameVertexStart;
        private int frameIndexBufferStart;
        private int queuedVertexCount;
        private int queuedIndexCount;
        private int vertexCount;
        private int indexCount;
        private D3D12Texture currentTexture;
        private D3D12PrimitiveType currentPrimitiveType = D3D12PrimitiveType.Triangles;
        private int currentDrawMode;
        private RenderEffectPass activeRenderEffectPass;
        private Image[] effectTextures = [];
        private int boundColorCount;
        private RenderEffectParameterSnapshot activeRenderEffectParameters;
        private HRenderContext activeRenderEffectContext;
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
        private D3D12DeviceImage whitePixel;
        private bool renderTargetBound;
        private nuint appliedPipelineState;
        private D3DPrimitiveTopology appliedPrimitiveTopology;
        private bool appliedPrimitiveTopologyValid;
        private ulong appliedSrv;
        private bool appliedSrvValid;
        private readonly List<DeferredResourceRelease> pendingResourceReleases = new();
        private readonly List<DeferredResourceRelease> deferredResourceReleases = new();
        private bool disposed;
        private readonly bool supportsBc7Textures;
        public D3D12GraphicsDriver(IGraphicsDriverHost host) : this(host, 0)
        {
        }

        // The caller keeps the CoreWindow COM reference alive through construction.
        public D3D12GraphicsDriver(IGraphicsDriverHost host, nint coreWindow)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            RenderDevice = new D3D12RenderDevice(this);
            try
            {
                CreateDeviceResources(coreWindow);
                if (SupportsComputeShaderModel())
                    this.computeDevice = new D3D12ComputeDevice(this, SupportsComputeStorageImages());
                this.supportsBc7Textures = ProbeBc7TextureSupport();
            }
            catch
            {
                ReleaseDeviceResources();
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
        public bool SupportsRenderEffects => true;

        public void Present()
        {
            if (this.disposed || !HasHandle(this.swapChain))
            {
                return;
            }

            Flush();
            ResolveMultisampleTarget();
            TransitionBackBuffer(this.frameIndex, ResourceStates.Present);
            int submittedFrameIndex = this.frameIndex;
            _ = SubmitCommandList();
            Check(this.swapChain.Present(this.host.VerticalSync ? 1u : 0u, 0));
            // Present uses the same direct queue, so this fence must be signaled afterward
            // to cover both rendering and the swap chain's use of this frame's resources.
            ulong submittedFenceValue = Signal();
            RetirePendingResourceReleases(submittedFenceValue);
            this.frameFenceValues[submittedFrameIndex] = submittedFenceValue;
            this.frameIndex = (int)this.swapChain.GetCurrentBackBufferIndex();
            this.renderTargetBound = false;
            CollectDeferredResourceReleases();
        }

        internal void InvokeOnD3D12Thread(Action action)
        {
            this.host.InvokeOnRenderThread(action);
        }

        internal T InvokeOnD3D12Thread<T>(Func<T> action)
        {
            return this.host.InvokeOnRenderThread(action);
        }

        public void OnClientSizeChanged()
        {
            if (!this.host.IsRenderThread)
            {
                InvokeOnD3D12Thread(OnClientSizeChanged);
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
            ExecuteAndWait();
            WaitForGpu();
            ReleaseBackBuffers();
            Check(this.swapChain.ResizeBuffers(FrameCount, (uint)width, (uint)height, DxgiFormat.FormatB8G8R8A8Unorm, 0));
            this.frameIndex = (int)this.swapChain.GetCurrentBackBufferIndex();
            CreateBackBufferViews();
            this.renderTargetBound = false;
        }

        private readonly Dictionary<DxgiFormat,bool> assetFormats = new();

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
            if (!host.IsRenderThread) return InvokeOnD3D12Thread(() => SupportsAssetTexture(encoding,mips));
            if (assetFormats.TryGetValue(format,out bool supported)) return supported;
            try
            {
                using var probe = CreateTextureResource(4,4,format,false,encoding.StartsWith("bc",StringComparison.Ordinal),ResourceStates.PixelShaderResource);
                return assetFormats[format] = true;
            }
            catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException)
            { return assetFormats[format] = false; }
        }

        public DeviceImage CreateAssetTexture(string encoding, IReadOnlyList<Assets.AssetMip> mips, ReadOnlyMemory<byte> data)
        {
            if (!host.IsRenderThread) return InvokeOnD3D12Thread(() => CreateAssetTexture(encoding,mips,data));
            var first = mips[0];
            var texture = CreateTextureResource(first.Width,first.Height,AssetFormat(encoding),false,encoding.StartsWith("bc",StringComparison.Ordinal),ResourceStates.PixelShaderResource,mips.Count);
            try
            {
                for (int i = 0; i < mips.Count; i++)
                {
                    var m = mips[i];
                    var source = data.Span.Slice(checked((int)m.Offset),m.Length);
                    UploadTextureBytes(texture,0,0,m.Width,m.Height,source,m.RowPitch,texture.Format,mipLevel:i);
                }
                return new D3D12DeviceImage(this,texture,true,0,0,first.Width,first.Height);
            }
            catch { texture.Dispose(); throw; }
        }

        public DeviceImage CreateImage(int width, int height)
        {
            D3D12Texture texture = CreateNativeTexture(width, height, false);
            return new D3D12DeviceImage(this, texture, true, 0, 0, width, height);
        }

        public DeviceImage CreateImage(ReadOnlySpan<ushort> pixels, int width, int height, PixelFormat format)
        {
            byte[] rgba = Assets.AssetTextureUpload.ExpandPackedPixels(pixels, width, height, format);
            D3D12DeviceImage image = (D3D12DeviceImage)CreateImage(width, height);
            try
            {
                UploadTextureRgba(image.Texture, 0, 0, width, height, rgba);
                return image;
            }
            catch { image.Dispose(); throw; }
        }

        public DeviceImage CreateRenderTarget(int width, int height)
        {
            D3D12Texture texture = CreateNativeTexture(width, height, true);
            return new D3D12DeviceImage(this, texture, true, 0, 0, width, height);
        }

        public Image CreateImage(Image parent, int s, int t, int width, int height)
        {
            return new Image(parent, s, t, width, height);
        }

        public DeviceImage CreateImageFromNativeTexture(object nativeTexture, int s, int t, int width, int height)
        {
            if (nativeTexture is not D3D12Texture texture)
            {
                throw new ArgumentException("Expected a D3D12 texture.", nameof(nativeTexture));
            }

            return new D3D12DeviceImage(this, texture, false, s, t, width, height);
        }

        public DeviceImage CreateImageFromNativeRenderTarget(object nativeRenderTarget)
        {
            if (nativeRenderTarget is not D3D12Texture texture || !texture.IsRenderTarget)
            {
                throw new ArgumentException("Expected a D3D12 render target texture.", nameof(nativeRenderTarget));
            }

            return new D3D12DeviceImage(this, texture, false, 0, 0, texture.Width, texture.Height);
        }

        public DeviceImage CreateImageCopy(Image image)
        {
            if (Assets.AssetImage.TryCopy(this, image, out var assetCopy)) return assetCopy;
            D3D12Texture source = GetTexture(image);
            D3D12DeviceImage copy = (D3D12DeviceImage)CreateImage(source.Width, source.Height);
            int[] data = new int[source.Width * source.Height];
            GetImageData(image, data);
            SetImageData(copy, data);
            return copy;
        }

        public void GetImageData(Image image, int[] data)
        {
            if (Assets.AssetImage.Read(this, image, data)) return;
            D3D12Texture texture = GetTexture(image);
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
            D3D12Texture texture = GetTexture(image);
            byte[] rgba = ConvertPackedAbgrToRgba(data, texture.Width, texture.Height);
            UploadTextureRgba(texture, 0, 0, texture.Width, texture.Height, rgba);
        }

        public void SetImageData(Image image, Rect? destination, Array data)
        {
            if (Assets.AssetImage.Write(this, image, destination, data)) return;
            D3D12Texture texture = GetTexture(image);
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

        internal D3D12Texture CreateNativeTexture(int width, int height, bool renderTarget)
        {
            if (!this.host.IsRenderThread)
            {
                return InvokeOnD3D12Thread(() => CreateNativeTexture(width, height, renderTarget));
            }

            D3D12Texture texture = CreateTextureResource(Math.Max(1, width), Math.Max(1, height), renderTarget ? DxgiFormat.FormatB8G8R8A8Unorm : DxgiFormat.FormatR8G8B8A8Unorm, renderTarget, false, ResourceStates.PixelShaderResource);
            this.ownedTextures.Add(texture);
            return texture;
        }

        private bool ProbeBc7TextureSupport()
        {
            try
            {
                using D3D12Texture probe = CreateTextureResource(4, 4, DxgiFormat.FormatBC7Unorm, false, true, ResourceStates.PixelShaderResource);
                return true;
            }
            catch
            {
                return false;
            }
        }

        internal void UploadTextureData(D3D12Texture texture, int x, int y, int width, int height, ReadOnlySpan<byte> rgba)
        {
            UploadTextureRgba(texture, x, y, width, height, rgba);
        }

        internal void UploadTextureRgba(D3D12Texture texture, int x, int y, int width, int height, ReadOnlySpan<byte> rgba)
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
                InvokeOnD3D12Thread(() => UploadTextureRgba(texture, x, y, width, height, copy));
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

            if (this.currentContext != context)
            {
                Flush();
                ResolveMultisampleTarget();
                this.currentContext = context;
                this.multisampleTarget = context.IsScreen ? null : GetTexture(context.Image);
                if (this.multisampleTarget != null && !HasHandle(this.multisampleTarget.MultisampleColor))
                    this.multisampleTarget = null;
                this.renderTargetBound = false;
            }

            this.currentTransform = GetCurrentTransform();
            this.currentTransformStackVersion = Context.TransformStackVersion;
            this.cachedBatchClipValid = false;
        }

        // Construct callbacks only when a caller needs to switch threads.
        private void DispatchSetCurrentContext(HRenderContext context) =>
            InvokeOnD3D12Thread(() => SetCurrentContext(context));

        private void DispatchClear(Color color) => InvokeOnD3D12Thread(() => Clear(color));
        private void DispatchClearRect(Rect rect) => InvokeOnD3D12Thread(() => ClearRect(rect));

        internal void Clear(Color color)
        {
            if (!this.host.IsRenderThread)
            {
                DispatchClear(color);
                return;
            }

            Flush();
            EnsureRenderTargetBound();
            float* clearColor = stackalloc float[4]
            {
                ToFloat(color.Red),
                ToFloat(color.Green),
                ToFloat(color.Blue),
                ToFloat(color.Alpha)
            };
            this.commandList.ClearRenderTargetView(GetCurrentRenderTargetView(), clearColor, 0, (Box2D<int>*)null);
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

            rect = Context.MapOutputClearRect(this.currentContext, rect);

            Flush();
            EnsureRenderTargetBound();
            Box2D<int> rawRect = ToBox2D(rect);
            float* clearColor = stackalloc float[4]
            {
                0f,
                0f,
                0f,
                0f
            };
            this.commandList.ClearRenderTargetView(GetCurrentRenderTargetView(), clearColor, 1, &rawRect);
        }

        internal bool ConfigureBatch(D3D12PrimitiveType primitiveType, Image textureImage, int drawMode, Rect? clipRect, float offsetX, float offsetY)
        {
            D3D12Texture texture = textureImage == null ? null : GetTexture(textureImage);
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
                    scissorRect = D3D12RenderDevice.GetDeviceClipRect(Context, sourceClip, this.currentContext, this.currentTransform);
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

        internal void AddQuad(Image image, FRect destination, Rect source, Color color, bool extraOffset, bool sourceOffsetsUsed, D3D12BatchEffects effects, bool additive, Transform2D? localTransform = null, Vector2 center = default)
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

            bool mirrorX = (effects & D3D12BatchEffects.MirrorHorizontally) != 0;
            bool mirrorY = (effects & D3D12BatchEffects.MirrorVertically) != 0;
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
            bool indexed = this.currentPrimitiveType == D3D12PrimitiveType.Triangles;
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

        internal D3D12DeviceImage GetWhitePixelImage()
        {
            if (this.whitePixel != null && !this.whitePixel.IsDisposed)
            {
                return this.whitePixel;
            }

            this.whitePixel = (D3D12DeviceImage)CreateImage(1, 1);
            UploadTextureRgba(this.whitePixel.Texture, 0, 0, 1, 1, new byte[] { 255, 255, 255, 255 });
            return this.whitePixel;
        }

        internal void SetRenderEffectState(RenderEffectPass pass, in RenderEffectParameterSnapshot parameters, HRenderContext context)
        {
            Flush();
            this.activeRenderEffectPass = pass;
            effectTextures = pass?.TextureSlots ?? [];
            this.activeRenderEffectParameters = parameters;
            this.activeRenderEffectContext = context;
        }

        internal D3D12Texture GetTexture(Image image)
        {
            Image renderSource = image?.GetRenderSource();
            if (renderSource is D3D12DeviceImage deviceImage && deviceImage.Texture != null)
            {
                return deviceImage.Texture;
            }

            if (renderSource is MemoryImage memoryImage && memoryImage.Bits != null)
            {
                // Additive blending is encoded in each vertex's alpha, so both draw modes use
                // identical texels and can share one native texture.
                MemoryImageRenderData renderData = memoryImage.GetRenderData(false);
                if (renderData.NativeData is D3D12Texture cachedTexture && !cachedTexture.IsDisposed && !renderData.IsStale)
                {
                    return cachedTexture;
                }

                D3D12Texture texture = CreateNativeTexture(memoryImage.TextureWidth, memoryImage.TextureHeight, false);
                UploadTextureRgba(texture, 0, 0, texture.Width, texture.Height, ConvertPackedArgbToRgba(memoryImage.Bits, texture.Width, texture.Height));
                renderData.NativeData = texture;
                renderData.MarkCurrent();
                return texture;
            }

            throw new ArgumentException("Expected a D3D12 device image or memory image with bits.", nameof(image));
        }

        internal void DeleteTexture(D3D12Texture texture)
        {
            if (!this.host.IsRenderThread)
            {
                InvokeOnD3D12Thread(() => DeleteTexture(texture));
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
                if (ReferenceEquals(currentTexture, texture)) currentTexture = null;
                if (currentContext.ContainsNativeTarget(texture))
                {
                    ResolveMultisampleTarget();
                    this.multisampleTarget = null;
                    currentContext = HRenderContext.Screen;
                    renderTargetBound = false;
                }
                if (appliedSrvValid && appliedSrv == texture.Srv.Ptr) appliedSrvValid = false;
            }
            ComPtr<ID3D12Resource> resource = texture.ReleaseResource();
            if (!HasHandle(resource))
            {
                return;
            }

            if (this.disposed)
            {
                DisposeIfSet(resource);
                DisposeIfSet(texture.Depth);
                DisposeIfSet(texture.MultisampleColor);
                return;
            }

            DeferResourceRelease(texture.MultisampleColor);
            DeferResourceRelease(texture.Depth);
            texture.Depth = default;
            DeferResourceRelease(resource, texture.SrvIndex, texture.RtvIndex, texture.UavIndex);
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

        private static bool Succeeded(int result)
        {
            return result >= 0;
        }

        private static bool HasHandle<T>(ComPtr<T> value)
            where T : unmanaged
        {
            return value.Handle != null;
        }

        private static void DisposeIfSet<T>(ComPtr<T> value)
            where T : unmanaged
        {
            if (HasHandle(value))
            {
                D3D12Compat.Release(value);
            }
        }

        private void CreateDeviceResources(nint coreWindow)
        {
            Check(this.dxgi.CreateDXGIFactory2(0, out this.factory));
            this.device = CreateBestDevice(this.factory);
            CommandQueueDesc commandQueueDescription = new(CommandListType.Direct);
            Check(this.device.CreateCommandQueue(ref commandQueueDescription, out this.commandQueue));
            for (int i = 0; i < this.commandAllocators.Length; i++)
            {
                this.commandAllocators[i] = this.device.CreateCommandAllocator<ID3D12CommandAllocator>(CommandListType.Direct);
            }

            Check(this.device.CreateCommandList<ID3D12CommandAllocator, ID3D12PipelineState, ID3D12GraphicsCommandList>(0, CommandListType.Direct, this.commandAllocators[0], default, out this.commandList));
            Check(this.commandList.Close());
            Check(this.device.CreateFence(0, FenceFlags.None, out this.fence));
            this.fenceEvent = new AutoResetEvent(false);
            this.rtvDescriptorSize = (int)this.device.GetDescriptorHandleIncrementSize(DescriptorHeapType.Rtv);
            this.srvDescriptorSize = (int)this.device.GetDescriptorHandleIncrementSize(DescriptorHeapType.CbvSrvUav);
            DescriptorHeapDesc rtvHeapDescription = new(DescriptorHeapType.Rtv, RtvCapacity);
            Check(this.device.CreateDescriptorHeap(ref rtvHeapDescription, out this.rtvHeap));
            DescriptorHeapDesc srvHeapDescription = new(DescriptorHeapType.CbvSrvUav, ShaderVisibleSrvCapacity, DescriptorHeapFlags.ShaderVisible);
            Check(this.device.CreateDescriptorHeap(ref srvHeapDescription, out this.srvHeap));
            CreateSwapChain(coreWindow);
            CreatePipelineResources();
            CreateVertexBuffer();
            CreateIndexBuffer();
            CreateRenderEffectConstantBuffer();
            CreateBackBufferViews();
            GetWhitePixelImage();
        }

        private ComPtr<ID3D12Device> CreateBestDevice(ComPtr<IDXGIFactory4> factory)
        {
            if (Succeeded(factory.QueryInterface(out ComPtr<IDXGIFactory6> factory6)))
            {
                try
                {
                    for (uint adapterIndex = 0; ; adapterIndex++)
                    {
                        if (!Succeeded(factory6.EnumAdapterByGpuPreference(adapterIndex, GpuPreference.HighPerformance, out ComPtr<IDXGIAdapter1> adapter)))
                        {
                            break;
                        }

                        try
                        {
                            if (IsSoftwareAdapter(adapter))
                            {
                                continue;
                            }

                            if (Succeeded(this.d3d12.CreateDevice<IDXGIAdapter1, ID3D12Device>(adapter, D3DFeatureLevel.Level110, out ComPtr<ID3D12Device> result)))
                            {
                                return result;
                            }
                        }
                        finally
                        {
                            DisposeIfSet(adapter);
                        }
                    }
                }
                finally
                {
                    DisposeIfSet(factory6);
                }
            }

            Check(factory.QueryInterface(out ComPtr<IDXGIFactory1> factory1));
            try
            {
                for (uint adapterIndex = 0; ; adapterIndex++)
                {
                    ComPtr<IDXGIAdapter1> adapter = default;
                    if (!Succeeded(factory1.EnumAdapters1(adapterIndex, ref adapter)))
                    {
                        break;
                    }

                    try
                    {
                        if (IsSoftwareAdapter(adapter))
                        {
                            continue;
                        }

                        if (Succeeded(this.d3d12.CreateDevice<IDXGIAdapter1, ID3D12Device>(adapter, D3DFeatureLevel.Level110, out ComPtr<ID3D12Device> result)))
                        {
                            return result;
                        }
                    }
                    finally
                    {
                        DisposeIfSet(adapter);
                    }
                }
            }
            finally
            {
                DisposeIfSet(factory1);
            }

            Guid deviceGuid = ID3D12Device.Guid;
            void* nativeDevice = null;
            Check(this.d3d12.CreateDevice((IUnknown*)null, D3DFeatureLevel.Level110, &deviceGuid, &nativeDevice));
            return D3D12Compat.Attach((ID3D12Device*)nativeDevice);
        }

        private static bool IsSoftwareAdapter(ComPtr<IDXGIAdapter1> adapter)
        {
            AdapterDesc1 description = default;
            Check(adapter.GetDesc1(ref description));
            return (description.Flags & (uint)AdapterFlag.Software) != 0;
        }

        private void CreateSwapChain(nint coreWindow)
        {
            SwapChainDesc1 description = new()
            {
                Width = (uint)Math.Max(1, this.host.BackBufferWidth),
                Height = (uint)Math.Max(1, this.host.BackBufferHeight),
                Format = DxgiFormat.FormatB8G8R8A8Unorm,
                Stereo = false,
                SampleDesc = new SampleDesc(1, 0),
                BufferUsage = DxgiApi.UsageRenderTargetOutput,
                BufferCount = FrameCount,
                Scaling = Scaling.Stretch,
                SwapEffect = coreWindow != 0 ? SwapEffect.FlipSequential : SwapEffect.FlipDiscard,
                AlphaMode = coreWindow != 0 ? AlphaMode.Unspecified : AlphaMode.Ignore,
                Flags = 0
            };
            Check(this.factory.QueryInterface(out ComPtr<IDXGIFactory2> factory2));
            try
            {
                ComPtr<IDXGISwapChain1> swapChain1 = default;
                if (coreWindow != 0)
                {
                    Check(factory2.CreateSwapChainForCoreWindow(this.commandQueue, coreWindow, &description, ref swapChain1));
                }
                else
                {
                    Check(factory2.CreateSwapChainForHwnd<ID3D12CommandQueue, IDXGIOutput, IDXGISwapChain1>(this.commandQueue, this.host.WindowHandle, &description, null, default, ref swapChain1));
                }

                try
                {
                    Check(swapChain1.QueryInterface(out this.swapChain));
                }
                finally
                {
                    DisposeIfSet(swapChain1);
                }
            }
            finally
            {
                DisposeIfSet(factory2);
            }

            if (coreWindow == 0)
            {
                Check(this.factory.MakeWindowAssociation(this.host.WindowHandle, DxgiMwaNoAltEnter));
            }

            this.frameIndex = (int)this.swapChain.GetCurrentBackBufferIndex();
        }

        private void CreateBackBufferViews()
        {
            CpuDescriptorHandle start = this.rtvHeap.GetCPUDescriptorHandleForHeapStart();
            for (int i = 0; i < FrameCount; i++)
            {
                Check(this.swapChain.GetBuffer((uint)i, out this.backBuffers[i]));
                this.backBufferStates[i] = ResourceStates.Present;
                this.backBufferRtvs[i] = Offset(start, i, this.rtvDescriptorSize);
                this.device.CreateRenderTargetView(this.backBuffers[i], (RenderTargetViewDesc*)null, this.backBufferRtvs[i]);
            }
        }

        private void ReleaseBackBuffers()
        {
            DisposeIfSet(screenDepth);
            screenDepth = default;
            for (int i = 0; i < this.backBuffers.Length; i++)
            {
                if (HasHandle(this.backBuffers[i]))
                {
                    DisposeIfSet(this.backBuffers[i]);
                    this.backBuffers[i] = default;
                }

                this.backBufferStates[i] = ResourceStates.Present;
            }
        }

        private void CreatePipelineResources()
        {
            rootSignature = CreateRootSignature(false);
            byte[] batchVertexShader = D3D12ShaderBytecode.BatchVertexShader.ToArray();
            byte[] batchPixelShader = D3D12ShaderBytecode.BatchPixelShader.ToArray();
            byte* positionSemantic = stackalloc byte[]
            {
                (byte)'P',
                (byte)'O',
                (byte)'S',
                (byte)'I',
                (byte)'T',
                (byte)'I',
                (byte)'O',
                (byte)'N',
                0
            };
            byte* texcoordSemantic = stackalloc byte[]
            {
                (byte)'T',
                (byte)'E',
                (byte)'X',
                (byte)'C',
                (byte)'O',
                (byte)'O',
                (byte)'R',
                (byte)'D',
                0
            };
            byte* colorSemantic = stackalloc byte[]
            {
                (byte)'C',
                (byte)'O',
                (byte)'L',
                (byte)'O',
                (byte)'R',
                0
            };
            InputElementDesc* inputElements = stackalloc InputElementDesc[3]
            {
                new(positionSemantic, 0, DxgiFormat.FormatR32G32Float, 0, 0, InputClassification.PerVertexData, 0),
                new(texcoordSemantic, 0, DxgiFormat.FormatR32G32Float, 0, 8, InputClassification.PerVertexData, 0),
                new(colorSemantic, 0, DxgiFormat.FormatR32G32B32A32Float, 0, 16, InputClassification.PerVertexData, 0)
            };
            fixed (byte* batchVertexShaderBytes = batchVertexShader)
            fixed (byte* batchPixelShaderBytes = batchPixelShader)
            {
                GraphicsPipelineStateDesc description = CreatePipelineStateDescription(inputElements, batchVertexShaderBytes, batchVertexShader.Length, batchPixelShaderBytes, batchPixelShader.Length, PrimitiveTopologyType.Triangle);
                Check(this.device.CreateGraphicsPipelineState(ref description, out this.batchTrianglePipelineState));
                description.PrimitiveTopologyType = PrimitiveTopologyType.Line;
                Check(this.device.CreateGraphicsPipelineState(ref description, out this.batchLinePipelineState));
                description.PrimitiveTopologyType = PrimitiveTopologyType.Triangle;
                SetBlendMode(ref description, DrawMode.Multiply);
                Check(this.device.CreateGraphicsPipelineState(ref description, out this.multiplyTrianglePipelineState));
                description.PrimitiveTopologyType = PrimitiveTopologyType.Line;
                Check(this.device.CreateGraphicsPipelineState(ref description, out this.multiplyLinePipelineState));
                description.PrimitiveTopologyType = PrimitiveTopologyType.Triangle;
                SetBlendMode(ref description, DrawMode.Screen);
                Check(this.device.CreateGraphicsPipelineState(ref description, out this.screenTrianglePipelineState));
                description.PrimitiveTopologyType = PrimitiveTopologyType.Line;
                Check(this.device.CreateGraphicsPipelineState(ref description, out this.screenLinePipelineState));
                description.PrimitiveTopologyType = PrimitiveTopologyType.Triangle;
                SetBlendMode(ref description, DrawMode.SourceAlphaDestinationAlpha);
                Check(this.device.CreateGraphicsPipelineState(ref description, out this.sourceAlphaDestinationAlphaTrianglePipelineState));
                description.PrimitiveTopologyType = PrimitiveTopologyType.Line;
                Check(this.device.CreateGraphicsPipelineState(ref description, out this.sourceAlphaDestinationAlphaLinePipelineState));
            }
        }

        private ComPtr<ID3D12RootSignature> CreateRootSignature(bool forMeshes)
        {
            uint slotCount = forMeshes ? 1u : 16u;
            DescriptorRange* ranges = stackalloc DescriptorRange[(int)slotCount];
            RootParameter* rootParameters = stackalloc RootParameter[17];
            rootParameters[0] = new RootParameter
            {
                ParameterType = RootParameterType.TypeCbv,
                ShaderVisibility = ShaderVisibility.All
            };
            rootParameters[0].Descriptor = new RootDescriptor
            {
                ShaderRegister = 0,
                RegisterSpace = 0
            };
            for (uint slot = 0; slot < slotCount; slot++)
            {
                ranges[slot] = new DescriptorRange(DescriptorRangeType.Srv, 1, slot, 0, DescriptorRangeOffsetAppend);
                rootParameters[1 + slot] = new RootParameter { ParameterType = RootParameterType.TypeDescriptorTable, ShaderVisibility = ShaderVisibility.Pixel };
                rootParameters[1 + slot].DescriptorTable = new RootDescriptorTable(1, ranges + slot);
            }
            if (forMeshes)
            {
                rootParameters[0].ParameterType = RootParameterType.Type32BitConstants;
                rootParameters[0].Constants = new RootConstants(0, 0, (uint)sizeof(MeshConstants) / 4);
                rootParameters[2] = new RootParameter { ParameterType = RootParameterType.TypeCbv, ShaderVisibility = ShaderVisibility.Vertex };
                rootParameters[2].Descriptor = new RootDescriptor { ShaderRegister = 1 };
            }
            TextureAddressMode address = forMeshes ? TextureAddressMode.Wrap : TextureAddressMode.Clamp;
            StaticSamplerDesc* samplers = stackalloc StaticSamplerDesc[(int)slotCount];
            for (uint slot = 0; slot < slotCount; slot++)
                samplers[slot] = new(Filter.MinMagMipLinear, address, address, address, 0f, 1, ComparisonFunc.Always, StaticBorderColor.TransparentBlack, 0f, float.MaxValue, slot, 0, ShaderVisibility.Pixel);
            RootSignatureDesc description = new(forMeshes ? 3u : 1u + slotCount, rootParameters, slotCount, samplers, RootSignatureFlags.AllowInputAssemblerInputLayout | RootSignatureFlags.DenyHullShaderRootAccess | RootSignatureFlags.DenyDomainShaderRootAccess | RootSignatureFlags.DenyGeometryShaderRootAccess);
            ComPtr<ID3D10Blob> serializedRootSignature = default;
            ComPtr<ID3D10Blob> errorBlob = default;
            try
            {
                Check(this.d3d12.SerializeRootSignature(&description, D3DRootSignatureVersion.Version1, ref serializedRootSignature, ref errorBlob));
                Check(this.device.CreateRootSignature(0, D3D12Compat.GetBufferPointer(serializedRootSignature), D3D12Compat.GetBufferSize(serializedRootSignature), out var signature));
                return signature;
            }
            finally
            {
                if (HasHandle(errorBlob))
                {
                    DisposeIfSet(errorBlob);
                }

                if (HasHandle(serializedRootSignature))
                {
                    DisposeIfSet(serializedRootSignature);
                }
            }
        }

        private GraphicsPipelineStateDesc CreatePipelineStateDescription(InputElementDesc* inputElements, byte* vertexShader, int vertexShaderLength, byte* pixelShader, int pixelShaderLength, PrimitiveTopologyType primitiveTopologyType, uint samples = 1)
        {
            BlendDesc blend = new(false, false);
            blend.RenderTarget[0] = new RenderTargetBlendDesc(true, false, Blend.One, Blend.InvSrcAlpha, BlendOp.Add, Blend.One, Blend.InvSrcAlpha, BlendOp.Add, LogicOp.Noop, (byte)ColorWriteEnable.All);
            GraphicsPipelineStateDesc description = new()
            {
                PRootSignature = this.rootSignature.Handle,
                VS = new ShaderBytecode(vertexShader, (nuint)vertexShaderLength),
                PS = new ShaderBytecode(pixelShader, (nuint)pixelShaderLength),
                BlendState = blend,
                SampleMask = uint.MaxValue,
                RasterizerState = new RasterizerDesc(FillMode.Solid, CullMode.None, false, 0, 0f, 0f, true, samples > 1, false, 0, ConservativeRasterizationMode.Off),
                DepthStencilState = new DepthStencilDesc(false, DepthWriteMask.Zero, ComparisonFunc.Always, false, 0, 0),
                InputLayout = new InputLayoutDesc(inputElements, 3),
                IBStripCutValue = IndexBufferStripCutValue.ValueDisabled,
                PrimitiveTopologyType = primitiveTopologyType,
                NumRenderTargets = 1,
                SampleDesc = new SampleDesc(samples, 0),
                Flags = PipelineStateFlags.None
            };
            description.RTVFormats[0] = DxgiFormat.FormatB8G8R8A8Unorm;
            return description;
        }

        private static void SetBlendMode(ref GraphicsPipelineStateDesc description, DrawMode drawMode)
        {
            RenderTargetBlendDesc target = description.BlendState.RenderTarget[0];
            target.SrcBlend = drawMode == DrawMode.Multiply ? Blend.DestColor : Blend.One;
            target.DestBlend = drawMode switch
            {
                DrawMode.Screen => Blend.InvSrcColor,
                DrawMode.SourceAlphaDestinationAlpha => Blend.DestAlpha,
                _ => Blend.InvSrcAlpha
            };
            bool sourceAlphaDestinationAlpha = drawMode == DrawMode.SourceAlphaDestinationAlpha;
            target.SrcBlendAlpha = sourceAlphaDestinationAlpha ? Blend.SrcAlpha : Blend.One;
            target.DestBlendAlpha = sourceAlphaDestinationAlpha ? Blend.DestAlpha : Blend.InvSrcAlpha;
            description.BlendState.RenderTarget[0] = target;
        }

        private ComPtr<ID3D12Resource> CreateCommittedResource(HeapType heapType, ResourceDesc description, ResourceStates initialState, ClearValue* clearValue)
        {
            HeapProperties heapProperties = new(heapType);
            Check(this.device.CreateCommittedResource(ref heapProperties, HeapFlags.None, ref description, initialState, clearValue, out ComPtr<ID3D12Resource> resource));
            return resource;
        }

        private static ResourceDesc CreateBufferDescription(ulong size)
        {
            return new ResourceDesc(ResourceDimension.Buffer, 0, size, 1, 1, 1, DxgiFormat.FormatUnknown, new SampleDesc(1, 0), TextureLayout.LayoutRowMajor, ResourceFlags.None);
        }

        private static ResourceDesc CreateTexture2DDescription(DxgiFormat format, int width, int height, ResourceFlags flags)
        {
            return new ResourceDesc(ResourceDimension.Texture2D, 0, (ulong)Math.Max(1, width), (uint)Math.Max(1, height), 1, 1, format, new SampleDesc(1, 0), TextureLayout.LayoutUnknown, flags);
        }

        private static ClearValue CreateClearValue(DxgiFormat format, float red, float green, float blue, float alpha)
        {
            ClearValue clearValue = new()
            {
                Format = format
            };
            clearValue.Anonymous.Color[0] = red;
            clearValue.Anonymous.Color[1] = green;
            clearValue.Anonymous.Color[2] = blue;
            clearValue.Anonymous.Color[3] = alpha;
            return clearValue;
        }

        private static CpuDescriptorHandle Offset(CpuDescriptorHandle handle, int index, int descriptorSize)
        {
            return new CpuDescriptorHandle((nuint)handle.Ptr + (nuint)(index * descriptorSize));
        }

        private static GpuDescriptorHandle Offset(GpuDescriptorHandle handle, int index, int descriptorSize)
        {
            return new GpuDescriptorHandle(handle.Ptr + (ulong)(index * descriptorSize));
        }

        private void CreateVertexBuffer()
        {
            int bufferSize = sizeof(D3D12Vertex) * QueuedVertexCapacity;
            this.vertexBuffer = CreateCommittedResource(HeapType.Upload, CreateBufferDescription((ulong)bufferSize), ResourceStates.GenericRead, null);
            void* mapped = null;
            Check(this.vertexBuffer.Map(0, (D3D12Range*)null, &mapped));
            this.mappedVertexBuffer = mapped;
            this.vertexBufferView = new VertexBufferView(this.vertexBuffer.GetGPUVirtualAddress(), (uint)bufferSize, (uint)sizeof(D3D12Vertex));
        }

        private void CreateIndexBuffer()
        {
            int bufferSize = sizeof(ushort) * QueuedIndexCapacity;
            this.indexBuffer = CreateCommittedResource(HeapType.Upload, CreateBufferDescription((ulong)bufferSize), ResourceStates.GenericRead, null);
            void* mapped = null;
            Check(this.indexBuffer.Map(0, (D3D12Range*)null, &mapped));
            this.mappedIndexBuffer = mapped;
            this.indexBufferView = new IndexBufferView(this.indexBuffer.GetGPUVirtualAddress(), (uint)bufferSize, DxgiFormat.FormatR16Uint);
        }

        private static void ReleaseUploadPage(ref UploadPage page)
        {
            if (page.Data != null) page.Resource.Unmap(0, (D3D12Range*)null);
            DisposeIfSet(page.Resource);
            page = default;
        }

        private void CreateRenderEffectConstantBuffer()
        {
            this.renderEffectConstantBuffer = CreateCommittedResource(HeapType.Upload, CreateBufferDescription(RenderEffectConstantBufferSize), ResourceStates.GenericRead, null);
            void* mapped = null;
            Check(this.renderEffectConstantBuffer.Map(0, (D3D12Range*)null, &mapped));
            this.mappedRenderEffectConstantBuffer = (byte*)mapped;
        }

        private D3D12Texture CreateTextureResource(int width, int height, DxgiFormat format, bool renderTarget, bool compressed, ResourceStates initialState, int mipCount = 1, ComPtr<ID3D12Resource> multisample = default, bool storage = false)
        {
            bool renderToTexture = renderTarget && !HasHandle(multisample);
            ResourceFlags flags = renderToTexture ? ResourceFlags.AllowRenderTarget : ResourceFlags.None;
            if (storage) flags |= ResourceFlags.AllowUnorderedAccess;
            ResourceDesc description = CreateTexture2DDescription(format, width, height, flags);
            description.MipLevels = checked((ushort)mipCount);
            ClearValue clearValue = CreateClearValue(format, 0f, 0f, 0f, 0f);
            ComPtr<ID3D12Resource> resource = CreateCommittedResource(HeapType.Default, description, initialState, renderToTexture ? &clearValue : null);
            D3D12Texture texture = new(this, resource, width, height, renderTarget, format, compressed, initialState);
            try
            {
                CreateTextureSrv(texture, mipCount);
                if (storage)
                {
                    texture.UavIndex = AllocateSlot(freeSrv, ref nextSrvIndex, ShaderVisibleSrvCapacity);
                    texture.Uav = Offset(srvHeap.GetGPUDescriptorHandleForHeapStart(), texture.UavIndex, srvDescriptorSize);
                    device.CreateTextureUnorderedAccessView(resource, Offset(srvHeap.GetCPUDescriptorHandleForHeapStart(), texture.UavIndex, srvDescriptorSize));
                }
                if (renderTarget)
                {
                    texture.RtvIndex = AllocateSlot(freeRtv, ref nextRtvIndex, RtvCapacity);
                    texture.Rtv = Offset(rtvHeap.GetCPUDescriptorHandleForHeapStart(), texture.RtvIndex, rtvDescriptorSize);
                    device.CreateRenderTargetView(renderToTexture ? resource : multisample, (RenderTargetViewDesc*)null, texture.Rtv);
                }
                return texture;
            }
            catch
            {
                ReleaseCompleted(new(resource, 0, texture.SrvIndex, texture.RtvIndex, texture.UavIndex));
                throw;
            }
        }

        private void CreateTextureSrv(D3D12Texture texture, int mipCount = 1)
        {
            int index = texture.SrvIndex = AllocateSlot(freeSrv, ref nextSrvIndex, ShaderVisibleSrvCapacity);
            CpuDescriptorHandle cpuHandle = Offset(this.srvHeap.GetCPUDescriptorHandleForHeapStart(), index, this.srvDescriptorSize);
            GpuDescriptorHandle gpuHandle = Offset(this.srvHeap.GetGPUDescriptorHandleForHeapStart(), index, this.srvDescriptorSize);
            ShaderResourceViewDesc description = new()
            {
                Format = texture.Format,
                ViewDimension = SrvDimension.Texture2D,
                Shader4ComponentMapping = DefaultShader4ComponentMapping
            };
            description.Texture2D = new Tex2DSrv(0, (uint)mipCount, 0, 0f);
            this.device.CreateShaderResourceView(texture.Resource, ref description, cpuHandle);
            texture.Srv = gpuHandle;
        }

        private int AllocateSlot(Stack<int> free, ref int next, int capacity)
        {
            if (free.TryPop(out int index)) return index;
            if (next < capacity) return next++;
            ExecuteAndWait();
            if (free.Count == 0 && deferredResourceReleases.Count != 0) WaitForFence(fenceValue);
            CollectDeferredResourceReleases();
            if (free.TryPop(out index)) return index;
            throw new InvalidOperationException("D3D12 descriptor heap is full.");
        }

        private void UploadTextureBytes(D3D12Texture texture, int x, int y, int width, int height, ReadOnlySpan<byte> data, int sourceRowByteCount, DxgiFormat sourceFormat, int rowCountOverride = 0, int mipLevel = 0)
        {
            if (texture.Format != sourceFormat)
                throw new InvalidOperationException($"Texture expects {texture.Format}, received {sourceFormat}.");
            Flush();
            int rowPitch = Align(sourceRowByteCount, (int)TextureDataPitchAlignment);
            int rowCount = rowCountOverride != 0 ? rowCountOverride : texture.IsCompressed ? GetBlockRowCount(height) : height;
            int uploadByteCount = checked(rowPitch * rowCount);
            if (data.Length < checked(rowCount * sourceRowByteCount)) throw new ArgumentException("Incomplete texture rows.", nameof(data));
            ref var page = ref ReserveUpload(uploadByteCount, TextureDataPlacementAlignment, out int offset);
            CopyTextureRows(page.Data + offset, data, sourceRowByteCount, rowPitch, rowCount);
            RecordTextureUpload(texture, x, y, width, height, sourceFormat, page.Resource, offset, rowPitch, mipLevel);
        }

        private ref UploadPage ReserveUpload(int length, int alignment, out int offset)
        {
            EnsureCommandList(); // Wait for this frame's fence before touching its mapped page.
            ref var page = ref uploadPages[frameIndex];
            offset = Align(uploadOffset, alignment);
            if (uploadOffset != 0 && offset > page.Capacity - length)
            {
                ExecuteAndWait();
                EnsureCommandList();
                offset = 0;
            }
            if (page.Capacity < length)
            {
                ReleaseUploadPage(ref page);
                int capacity = Math.Max(FrameTextureUploadBufferSize, length);
                var resource = CreateCommittedResource(HeapType.Upload, CreateBufferDescription((ulong)capacity), ResourceStates.GenericRead, null);
                void* mapped = null;
                try { Check(resource.Map(0, (D3D12Range*)null, &mapped)); }
                catch { DisposeIfSet(resource); throw; }
                page = new UploadPage { Resource = resource, Data = (byte*)mapped, Capacity = capacity };
            }
            uploadOffset = checked(offset + length);
            return ref page;
        }

        private static void CopyTextureRows(byte* destination, ReadOnlySpan<byte> data, int sourceRowByteCount, int rowPitch, int rowCount)
        {
            fixed (byte* source = data)
            {
                for (int row = 0; row < rowCount; row++)
                {
                    System.Buffer.MemoryCopy(source + row * sourceRowByteCount, destination + row * rowPitch, rowPitch, sourceRowByteCount);
                }
            }
        }

        private void RecordTextureUpload(D3D12Texture texture, int x, int y, int width, int height, DxgiFormat sourceFormat, ComPtr<ID3D12Resource> upload, int uploadOffset, int rowPitch,int mipLevel)
        {
            if (HasHandle(texture.MultisampleColor))
                throw new NotSupportedException("Draw into a multisampled scene target to change its pixels.");
            EnsureCommandList();
            Transition(texture, ResourceStates.CopyDest);
            PlacedSubresourceFootprint footprint = new()
            {
                Offset = (ulong)uploadOffset,
                Footprint = new SubresourceFootprint
                {
                    Format = sourceFormat,
                    Width = (uint)width,
                    Height = (uint)height,
                    Depth = 1,
                    RowPitch = (uint)rowPitch
                }
            };
            TextureCopyLocation destinationLocation = new(texture.Resource.Handle, TextureCopyType.SubresourceIndex, null, null, (uint)mipLevel);
            TextureCopyLocation sourceLocation = new(upload.Handle, TextureCopyType.PlacedFootprint, null, footprint, null);
            this.commandList.CopyTextureRegion(ref destinationLocation, (uint)x, (uint)y, 0, ref sourceLocation, (Box*)null);
            Transition(texture, ResourceStates.PixelShaderResource);
        }

        private byte[] ReadTextureRgba(D3D12Texture texture)
        {
            if (texture == null || texture.IsDisposed)
            {
                return Array.Empty<byte>();
            }

            if (!this.host.IsRenderThread)
            {
                return InvokeOnD3D12Thread(() => ReadTextureRgba(texture));
            }

            Flush();
            if (ReferenceEquals(this.multisampleTarget, texture)) ResolveMultisampleTarget();
            if (texture.Format != DxgiFormat.FormatR8G8B8A8Unorm && texture.Format != DxgiFormat.FormatB8G8R8A8Unorm)
            {
                throw new NotSupportedException($"Unsupported D3D12 readback format: {texture.Format}.");
            }

            int rowByteCount = checked(texture.Width * 4);
            int rowPitch = Align(rowByteCount, (int)TextureDataPitchAlignment);
            int readbackByteCount = checked(rowPitch * texture.Height);
            ComPtr<ID3D12Resource> readback = CreateCommittedResource(HeapType.Readback, CreateBufferDescription((ulong)readbackByteCount), ResourceStates.CopyDest, null);
            try
            {
                EnsureCommandList();
                Transition(texture, ResourceStates.CopySource);
                PlacedSubresourceFootprint footprint = new()
                {
                    Offset = 0,
                    Footprint = new SubresourceFootprint
                    {
                        Format = texture.Format,
                        Width = (uint)texture.Width,
                        Height = (uint)texture.Height,
                        Depth = 1,
                        RowPitch = (uint)rowPitch
                    }
                };
                TextureCopyLocation destinationLocation = new(readback.Handle, TextureCopyType.PlacedFootprint, null, footprint, null);
                TextureCopyLocation sourceLocation = new(texture.Resource.Handle, TextureCopyType.SubresourceIndex, null, null, 0u);
                this.commandList.CopyTextureRegion(ref destinationLocation, 0, 0, 0, ref sourceLocation, (Box*)null);
                Transition(texture, ResourceStates.PixelShaderResource);
                ExecuteAndWait();
                byte[] rgba = new byte[checked(rowByteCount * texture.Height)];
                void* mapped = null;
                Check(readback.Map(0, (D3D12Range*)null, &mapped));
                try
                {
                    byte* source = (byte*)mapped;
                    fixed (byte* destination = rgba)
                    {
                        for (int row = 0; row < texture.Height; row++)
                        {
                            System.Buffer.MemoryCopy(source + row * rowPitch, destination + row * rowByteCount, rowByteCount, rowByteCount);
                        }
                    }
                }
                finally
                {
                    readback.Unmap(0, (D3D12Range*)null);
                }

                return texture.Format == DxgiFormat.FormatB8G8R8A8Unorm ? ConvertBgraToRgba(rgba, texture.Width, texture.Height) : rgba;
            }
            finally
            {
                DisposeIfSet(readback);
            }
        }

        private static TextureRegion GetTextureRegion(Image image, D3D12Texture texture)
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
            this.vertices[this.vertexCount++] = new D3D12Vertex(x, y, u, v, color);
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

            bool lines = this.currentPrimitiveType == D3D12PrimitiveType.Lines;
            if (this.queuedVertexCount + this.vertexCount > this.frameVertexStart + FrameVertexCapacity || (!lines && this.queuedIndexCount + this.indexCount > this.frameIndexBufferStart + FrameIndexCapacity) || (this.commandListOpen && this.renderEffectConstantBufferOffset + RenderEffectConstantBufferStride > (this.frameIndex + 1) * FrameRenderEffectConstantBufferSize))
            {
                ExecuteAndWait();
            }

            bool hasEffect = activeRenderEffectPass != null && currentContext == activeRenderEffectContext;
            EnsureRenderTargetBound(colorCount: hasEffect ? currentContext.TargetCount : 1);
            var primary = hasEffect && effectTextures.Length > 0 && effectTextures[0] is { } explicitTexture
                ? GetTexture(explicitTexture) : currentTexture;
            if (primary != null) PrepareSample(primary);

            int vertexOffset = this.queuedVertexCount;
            int byteOffset = vertexOffset * sizeof(D3D12Vertex);
            fixed (D3D12Vertex* source = this.vertices)
            {
                System.Buffer.MemoryCopy(source, (byte*)this.mappedVertexBuffer + byteOffset, sizeof(D3D12Vertex) * (QueuedVertexCapacity - vertexOffset), this.vertexCount * sizeof(D3D12Vertex));
            }

            D3D12RenderEffectPipeline effectPipeline = this.activeRenderEffectPass != null && this.currentContext == this.activeRenderEffectContext
                ? GetRenderEffectPipeline(this.activeRenderEffectPass, (DrawMode)this.currentDrawMode)
                : default;
            var effectPipelineState = lines ? effectPipeline.LinePipelineState : effectPipeline.TrianglePipelineState;
            bool renderEffectActive = HasHandle(effectPipelineState);
            ApplyPipelineState(renderEffectActive ? effectPipelineState : GetBatchPipelineState(lines),
                lines ? D3DPrimitiveTopology.D3DPrimitiveTopologyLinelist : D3DPrimitiveTopology.D3DPrimitiveTopologyTrianglelist);
            if (renderEffectActive)
            {
                ApplyRenderEffectRootConstants(this.activeRenderEffectParameters);
                for (int slot = 1; slot < effectTextures.Length; slot++)
                {
                    D3D12Texture texture = effectTextures[slot] is { } image ? GetTexture(image) : GetWhitePixelImage().Texture;
                    PrepareSample(texture);
                    commandList.SetGraphicsRootDescriptorTable((uint)(1 + slot), texture.Srv);
                }
            }
            else
            {
                ApplyBatchRootConstants(this.currentTexture != null ? 1f : 0f);
            }

            ApplySrv((primary ?? GetWhitePixelImage().Texture).Srv);

            if (lines)
            {
                this.commandList.DrawInstanced((uint)this.vertexCount, 1, (uint)vertexOffset, 0);
            }
            else
            {
                int startIndex = this.queuedIndexCount;
                int indexByteOffset = startIndex * sizeof(ushort);
                fixed (ushort* sourceIndices = this.indices)
                {
                    System.Buffer.MemoryCopy(sourceIndices, (byte*)this.mappedIndexBuffer + indexByteOffset, sizeof(ushort) * (QueuedIndexCapacity - startIndex), this.indexCount * sizeof(ushort));
                }

                this.commandList.DrawIndexedInstanced((uint)this.indexCount, 1, (uint)startIndex, vertexOffset, 0);
                this.queuedIndexCount += this.indexCount;
            }

            this.queuedVertexCount += this.vertexCount;
            this.vertexCount = 0;
            this.indexCount = 0;
        }

        private void PrepareSample(D3D12Texture texture)
        {
            if (texture.Owner != this || texture.IsDisposed) throw new ArgumentException("Invalid D3D12 texture.");
            for (int i = 0; !currentContext.IsScreen && i < currentContext.TargetCount; i++)
                if (ReferenceEquals(texture, GetTexture(currentContext.GetTarget(i))))
                    throw new InvalidOperationException("Cannot sample an active render target.");
            Transition(texture, ResourceStates.PixelShaderResource);
        }

        private void EnsureRenderTargetBound(bool forMeshes = false, int colorCount = 1)
        {
            EnsureCommandList();
            this.multisampleDirty |= this.multisampleTarget != null;
            if (this.renderTargetBound && meshTargetBound == forMeshes && boundColorCount == colorCount)
            {
                return;
            }

            if (this.currentContext.IsScreen)
            {
                TransitionBackBuffer(this.frameIndex, ResourceStates.RenderTarget);
            }
            else
            {
                D3D12Texture texture = GetTexture(this.currentContext.Image);
                if (!texture.IsRenderTarget)
                {
                    throw new ArgumentException("Current D3D12 render context is not a render target.");
                }

                if (!HasHandle(texture.MultisampleColor)) Transition(texture, ResourceStates.RenderTarget);
            }

            CpuDescriptorHandle* views = stackalloc CpuDescriptorHandle[colorCount];
            views[0] = GetCurrentRenderTargetView();
            for (int i = 1; i < colorCount; i++)
            {
                var attachment = GetTexture(currentContext.GetTarget(i));
                if (attachment.Owner != this || !attachment.IsRenderTarget || attachment.IsDisposed) throw new ArgumentException("Invalid D3D12 color attachment.");
                Transition(attachment, ResourceStates.RenderTarget);
                views[i] = attachment.Rtv;
            }
            boundColorCount = colorCount;
            CpuDescriptorHandle depth = forMeshes ? CurrentDepthView() : default;
            this.commandList.OMSetRenderTargets((uint)colorCount, ref views[0], false, forMeshes ? &depth : null);
            this.commandList.SetGraphicsRootSignature(forMeshes ? meshSignature : rootSignature);
            this.appliedSrvValid = false;
            meshTargetBound = forMeshes;
            if (!forMeshes)
            {
                this.commandList.IASetVertexBuffers(0, 1, ref this.vertexBufferView);
                this.commandList.IASetIndexBuffer(ref this.indexBufferView);
            }
            this.constantCache.Invalidate();
            this.commandList.SetDescriptorHeaps(1, ref this.srvHeap);
            Viewport viewport = new(0f, 0f, GetCurrentTargetWidth(), GetCurrentTargetHeight(), 0f, 1f);
            this.commandList.RSSetViewports(1, ref viewport);
            ApplyScissor(!forMeshes && this.currentScissorEnabled, this.currentScissorRect);
            this.renderTargetBound = true;
        }

        private CpuDescriptorHandle GetCurrentRenderTargetView()
        {
            if (this.currentContext.IsScreen)
            {
                return this.backBufferRtvs[this.frameIndex];
            }

            D3D12Texture texture = GetTexture(this.currentContext.Image);
            return texture.Rtv;
        }

        private void SetScissorState(bool enabled, Rect rect)
        {
            Rect normalizedRect = enabled ? rect : default;
            if (this.currentScissorEnabled == enabled && (!enabled || this.currentScissorRect == normalizedRect))
            {
                return;
            }

            this.currentScissorEnabled = enabled;
            this.currentScissorRect = normalizedRect;
            if (this.commandListOpen && !meshTargetBound)
            {
                ApplyScissor(enabled, normalizedRect);
            }
        }

        private void ApplyScissor(bool enabled, Rect rect)
        {
            Box2D<int> rawRect = enabled && rect.Width > 0 && rect.Height > 0 ? ToBox2D(rect) : new Box2D<int>(0, 0, GetCurrentTargetWidth(), GetCurrentTargetHeight());
            this.commandList.RSSetScissorRects(1, ref rawRect);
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
            if (Context.GetTargetScales(this.currentContext) == null)
            {
                return null;
            }

            return Context.TransformStack.Count > 0 ? Context.TransformStack.Peek() : null;
        }

        private void RefreshCurrentTransform()
        {
            ulong transformStackVersion = Context.TransformStackVersion;
            if (this.currentTransformStackVersion == transformStackVersion)
            {
                return;
            }

            this.currentTransform = GetCurrentTransform();
            this.currentTransformStackVersion = transformStackVersion;
            this.cachedBatchClipValid = false;
        }

        private void EnsureCommandList()
        {
            if (this.commandListOpen)
            {
                return;
            }

            WaitForFrame(this.frameIndex);
            Check(this.commandAllocators[this.frameIndex].Reset());
            Check(this.commandList.Reset<ID3D12CommandAllocator, ID3D12PipelineState>(this.commandAllocators[this.frameIndex], default));
            this.commandListOpen = true;
            this.commandListGeneration++;
            this.renderTargetBound = false;
            this.frameVertexStart = this.frameIndex * FrameVertexCapacity;
            this.queuedVertexCount = this.frameVertexStart;
            this.frameIndexBufferStart = this.frameIndex * FrameIndexCapacity;
            this.queuedIndexCount = this.frameIndexBufferStart;
            this.uploadOffset = 0;
            this.renderEffectConstantBufferOffset = this.frameIndex * FrameRenderEffectConstantBufferSize;
            this.constantCache.Invalidate();
            this.appliedPipelineState = 0;
            this.appliedPrimitiveTopologyValid = false;
            this.appliedSrvValid = false;
        }

        private void ExecuteAndWait()
        {
            ulong value = ExecuteCommandList();
            if (value != 0)
            {
                WaitForFence(value);
            }

            this.uploadOffset = 0;
            CollectDeferredResourceReleases();
        }

        private ulong ExecuteCommandList()
        {
            if (!SubmitCommandList())
            {
                return 0;
            }

            ulong value = Signal();
            RetirePendingResourceReleases(value);
            return value;
        }

        private bool SubmitCommandList()
        {
            if (!this.commandListOpen)
            {
                return false;
            }

            Check(this.commandList.Close());
            this.commandQueue.ExecuteCommandLists(1, ref this.commandList);
            this.commandListOpen = false;
            return true;
        }

        private ulong Signal()
        {
            ulong value = ++this.fenceValue;
            Check(this.commandQueue.Signal(this.fence, value));
            return value;
        }

        private void WaitForFence(ulong value)
        {
            if (this.fence.GetCompletedValue() < value)
            {
                Check(this.fence.SetEventOnCompletion(value, (void*)this.fenceEvent.SafeWaitHandle.DangerousGetHandle()));
                this.fenceEvent.WaitOne();
            }
        }

        private void WaitForGpu()
        {
            if (!HasHandle(this.commandQueue) || !HasHandle(this.fence))
            {
                return;
            }

            ulong value = Signal();
            WaitForFence(value);
            CollectDeferredResourceReleases();
        }

        private void WaitForFrame(int index)
        {
            ulong value = this.frameFenceValues[index];
            if (value == 0)
            {
                return;
            }

            WaitForFence(value);
            this.frameFenceValues[index] = 0;
            CollectDeferredResourceReleases();
        }

        private void ApplyPipelineState(ComPtr<ID3D12PipelineState> pipelineState, D3DPrimitiveTopology primitiveTopology)
        {
            nuint pipelineStateAddress = (nuint)pipelineState.Handle;
            if (this.appliedPipelineState != pipelineStateAddress)
            {
                this.commandList.SetPipelineState(pipelineState);
                this.appliedPipelineState = pipelineStateAddress;
            }

            if (!this.appliedPrimitiveTopologyValid || this.appliedPrimitiveTopology != primitiveTopology)
            {
                this.commandList.IASetPrimitiveTopology(primitiveTopology);
                this.appliedPrimitiveTopology = primitiveTopology;
                this.appliedPrimitiveTopologyValid = true;
            }
        }

        private void ApplyBatchRootConstants(float textured)
        {
            SetRootConstants(textured, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f);
        }

        private ComPtr<ID3D12PipelineState> GetBatchPipelineState(bool lines)
        {
            if (this.multisampleTarget != null) return GetMultisampleBatchPipeline(lines);
            return this.currentDrawMode switch
            {
                (int)DrawMode.Multiply => lines ? this.multiplyLinePipelineState : this.multiplyTrianglePipelineState,
                (int)DrawMode.Screen => lines ? this.screenLinePipelineState : this.screenTrianglePipelineState,
                (int)DrawMode.SourceAlphaDestinationAlpha => lines ? this.sourceAlphaDestinationAlphaLinePipelineState : this.sourceAlphaDestinationAlphaTrianglePipelineState,
                _ => lines ? this.batchLinePipelineState : this.batchTrianglePipelineState
            };
        }

        private void ApplyRenderEffectRootConstants(in RenderEffectParameterSnapshot values)
        {
            Span<float> constants = stackalloc float[RenderEffectParameterSnapshot.Capacity];
            for (int i = 0; i < RenderEffectParameterSnapshot.Capacity; i++)
            {
                constants[i] = values[i];
            }

            SetRootConstantBuffer(constants);
        }

        private D3D12RenderEffectPipeline GetRenderEffectPipeline(RenderEffectPass pass, DrawMode drawMode)
        {
            DrawMode blendMode = drawMode == DrawMode.Additive ? DrawMode.Normal : drawMode;
            var key = (pass, blendMode, currentContext.TargetCount, CurrentSampleCount);
            if (!this.renderEffectPipelines.TryGetValue(key, out D3D12RenderEffectPipeline pipeline))
            {
                pipeline = CreateRenderEffectPipeline(pass, blendMode);
                this.renderEffectPipelines.Add(key, pipeline);
            }

            return pipeline;
        }

        private D3D12RenderEffectPipeline CreateRenderEffectPipeline(RenderEffectPass pass, DrawMode blendMode)
        {
            WindFxShader vertexDefinition = pass.VertexShader;
            WindFxShader pixelDefinition = pass.PixelShader;
            if (!IsD3D12RenderEffectShader(vertexDefinition, WindFxShaderStage.Vertex) || !IsD3D12RenderEffectShader(pixelDefinition, WindFxShaderStage.Fragment))
            {
                return default;
            }

            ComPtr<ID3D12PipelineState> createdTrianglePipelineState = default;
            ComPtr<ID3D12PipelineState> createdLinePipelineState = default;
            try
            {
                ReadOnlySpan<byte> vertexBytes = vertexDefinition.Data.Span;
                ReadOnlySpan<byte> pixelBytes = pixelDefinition.Data.Span;
                byte* positionSemantic = stackalloc byte[]
                {
                    (byte)'P',
                    (byte)'O',
                    (byte)'S',
                    (byte)'I',
                    (byte)'T',
                    (byte)'I',
                    (byte)'O',
                    (byte)'N',
                    0
                };
                byte* texcoordSemantic = stackalloc byte[]
                {
                    (byte)'T',
                    (byte)'E',
                    (byte)'X',
                    (byte)'C',
                    (byte)'O',
                    (byte)'O',
                    (byte)'R',
                    (byte)'D',
                    0
                };
                byte* colorSemantic = stackalloc byte[]
                {
                    (byte)'C',
                    (byte)'O',
                    (byte)'L',
                    (byte)'O',
                    (byte)'R',
                    0
                };
                InputElementDesc* inputElements = stackalloc InputElementDesc[3]
                {
                    new(positionSemantic, 0, DxgiFormat.FormatR32G32Float, 0, 0, InputClassification.PerVertexData, 0),
                    new(texcoordSemantic, 0, DxgiFormat.FormatR32G32Float, 0, 8, InputClassification.PerVertexData, 0),
                    new(colorSemantic, 0, DxgiFormat.FormatR32G32B32A32Float, 0, 16, InputClassification.PerVertexData, 0)
                };
                fixed (byte* vertexPointer = vertexBytes)
                fixed (byte* pixelPointer = pixelBytes)
                {
                    GraphicsPipelineStateDesc description = CreatePipelineStateDescription(inputElements, vertexPointer, vertexBytes.Length, pixelPointer, pixelBytes.Length, PrimitiveTopologyType.Triangle, CurrentSampleCount);
                    description.NumRenderTargets = (uint)currentContext.TargetCount;
                    for (int i = 1; i < currentContext.TargetCount; i++) description.RTVFormats[i] = description.RTVFormats[0];
                    SetBlendMode(ref description, blendMode);
                    Check(this.device.CreateGraphicsPipelineState(ref description, out createdTrianglePipelineState));
                    description.PrimitiveTopologyType = PrimitiveTopologyType.Line;
                    Check(this.device.CreateGraphicsPipelineState(ref description, out createdLinePipelineState));
                }

                return new D3D12RenderEffectPipeline(createdTrianglePipelineState, createdLinePipelineState);
            }
            catch (Exception exception)
            {
                DisposeIfSet(createdLinePipelineState);
                DisposeIfSet(createdTrianglePipelineState);
                Debug.Log(DebugType.Warn, $"[D3D12] Failed to create render-effect pipeline for pass '{pass.Definition.Name}': {exception.Message}");
                return default;
            }
        }

        private static bool IsD3D12RenderEffectShader(WindFxShader shader, WindFxShaderStage stage)
        {
            return shader != null && shader.Stage == stage && shader.CodeKind == WindFxShaderCodeKind.Binary && string.Equals(shader.Backend, "d3d12", StringComparison.OrdinalIgnoreCase) && string.Equals(shader.Format, "dxil", StringComparison.OrdinalIgnoreCase);
        }

        private void ApplySrv(GpuDescriptorHandle srv)
        {
            if (this.appliedSrvValid && this.appliedSrv == srv.Ptr)
            {
                return;
            }

            this.commandList.SetGraphicsRootDescriptorTable(1, srv);
            this.appliedSrv = srv.Ptr;
            this.appliedSrvValid = true;
        }

        private void DeferResourceRelease(ComPtr<ID3D12Resource> resource, int srv = -1, int rtv = -1, int uav = -1)
        {
            if (!HasHandle(resource))
            {
                return;
            }

            if (this.commandListOpen)
            {
                this.pendingResourceReleases.Add(new(resource, 0, srv, rtv, uav));
                return;
            }

            QueueDeferredResourceRelease(new(resource, fenceValue, srv, rtv, uav));
        }

        private void RetirePendingResourceReleases(ulong value)
        {
            foreach (var release in this.pendingResourceReleases)
            {
                QueueDeferredResourceRelease(release with { FenceValue = value });
            }

            this.pendingResourceReleases.Clear();
        }

        private void QueueDeferredResourceRelease(DeferredResourceRelease release)
        {
            if (release.FenceValue == 0 || this.fence.GetCompletedValue() >= release.FenceValue)
            {
                ReleaseCompleted(release);
                return;
            }

            this.deferredResourceReleases.Add(release);
        }

        private void ReleaseCompleted(DeferredResourceRelease release)
        {
            DisposeIfSet(release.Resource);
            if (release.Srv >= 0) freeSrv.Push(release.Srv);
            if (release.Rtv >= 0) freeRtv.Push(release.Rtv);
            if (release.Uav >= 0) freeSrv.Push(release.Uav);
            release.Release?.Invoke();
        }

        private void CollectDeferredResourceReleases()
        {
            if (!HasHandle(this.fence) || this.deferredResourceReleases.Count == 0)
            {
                return;
            }

            ulong completedValue = this.fence.GetCompletedValue();
            for (int i = this.deferredResourceReleases.Count - 1; i >= 0; i--)
            {
                DeferredResourceRelease release = this.deferredResourceReleases[i];
                if (release.FenceValue > completedValue)
                {
                    continue;
                }

                ReleaseCompleted(release);
                this.deferredResourceReleases.RemoveAt(i);
            }
        }

        private void Transition(D3D12Texture texture, ResourceStates targetState)
        {
            if (texture.State == targetState)
            {
                return;
            }

            EnsureCommandList();
            TransitionResource(texture.Resource, texture.State, targetState);
            texture.State = targetState;
            if (texture.IsRenderTarget || ReferenceEquals(this.currentTexture, texture))
            {
                this.renderTargetBound = false;
            }
        }

        private void TransitionBackBuffer(int index, ResourceStates targetState)
        {
            if (this.backBufferStates[index] == targetState)
            {
                return;
            }

            EnsureCommandList();
            TransitionResource(this.backBuffers[index], this.backBufferStates[index], targetState);
            this.backBufferStates[index] = targetState;
            this.renderTargetBound = false;
        }

        private void TransitionResource(ComPtr<ID3D12Resource> resource, ResourceStates before, ResourceStates after)
        {
            ResourceBarrier barrier = new()
            {
                Type = ResourceBarrierType.Transition,
                Flags = ResourceBarrierFlags.None
            };
            barrier.Transition = new ResourceTransitionBarrier(resource.Handle, ResourceBarrierAllSubresources, before, after);
            this.commandList.ResourceBarrier(1, ref barrier);
        }

        private void SetRootConstants(float c0x, float c0y, float c0z, float c0w, float c1x, float c1y, float c1z, float c1w, float c2x, float c2y, float c2z, float c2w)
        {
            Span<float> constants = stackalloc float[12]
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
            SetRootConstantBuffer(constants);
        }

        private void SetRootConstantBuffer(ReadOnlySpan<float> values)
        {
            if (!this.constantCache.Update(values))
            {
                return;
            }

            Span<byte> destination = new(this.mappedRenderEffectConstantBuffer + this.renderEffectConstantBufferOffset, RenderEffectConstantBufferStride);
            destination.Clear();
            MemoryMarshal.AsBytes(values).CopyTo(destination);
            this.commandList.SetGraphicsRootConstantBufferView(0, this.renderEffectConstantBuffer.GetGPUVirtualAddress() + (ulong)this.renderEffectConstantBufferOffset);
            this.renderEffectConstantBufferOffset += RenderEffectConstantBufferStride;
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



        private static void WriteRgb565(byte[] rgba, int dst, ushort value)
        {
            rgba[dst] = (byte)(((value >> 11) & 0x1F) * 255 / 31);
            rgba[dst + 1] = (byte)(((value >> 5) & 0x3F) * 255 / 63);
            rgba[dst + 2] = (byte)((value & 0x1F) * 255 / 31);
            rgba[dst + 3] = 255;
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

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            try
            {
                if (this.commandListOpen)
                {
                    ExecuteAndWait();
                }
                else
                {
                    WaitForGpu();
                }
            }
            finally
            {
                ReleaseDeviceResources();
            }
        }

        private void ReleaseDeviceResources()
        {
            this.disposed = true;
            this.computeDevice?.DisposeResources();
            ReleaseMeshResources();
            this.whitePixel?.Dispose();
            foreach (D3D12Texture texture in this.ownedTextures.ToArray())
            {
                DisposeIfSet(texture.Depth);
                DisposeIfSet(texture.MultisampleColor);
                DisposeIfSet(texture.ReleaseResource());
            }

            this.ownedTextures.Clear();
            foreach (var release in this.pendingResourceReleases)
            {
                ReleaseCompleted(release);
            }

            this.pendingResourceReleases.Clear();
            foreach (DeferredResourceRelease release in this.deferredResourceReleases)
            {
                ReleaseCompleted(release);
            }

            this.deferredResourceReleases.Clear();
            for (int i = 0; i < uploadPages.Length; i++) ReleaseUploadPage(ref uploadPages[i]);

            if (this.mappedVertexBuffer != null)
            {
                if (HasHandle(this.vertexBuffer))
                {
                    this.vertexBuffer.Unmap(0, (D3D12Range*)null);
                }

                this.mappedVertexBuffer = null;
            }

            if (this.mappedRenderEffectConstantBuffer != null)
            {
                if (HasHandle(this.renderEffectConstantBuffer))
                {
                    this.renderEffectConstantBuffer.Unmap(0, (D3D12Range*)null);
                }

                this.mappedRenderEffectConstantBuffer = null;
            }

            if (this.mappedIndexBuffer != null)
            {
                if (HasHandle(this.indexBuffer))
                {
                    this.indexBuffer.Unmap(0, (D3D12Range*)null);
                }

                this.mappedIndexBuffer = null;
            }

            DisposeIfSet(this.renderEffectConstantBuffer);
            DisposeIfSet(this.vertexBuffer);
            DisposeIfSet(this.indexBuffer);
            foreach (D3D12RenderEffectPipeline pipeline in this.renderEffectPipelines.Values)
            {
                DisposeIfSet(pipeline.LinePipelineState);
                DisposeIfSet(pipeline.TrianglePipelineState);
            }

            this.renderEffectPipelines.Clear();
            foreach (var pipeline in this.multisampleBatchPipelines.Values) DisposeIfSet(pipeline);
            this.multisampleBatchPipelines.Clear();
            DisposeIfSet(this.sourceAlphaDestinationAlphaLinePipelineState);
            DisposeIfSet(this.sourceAlphaDestinationAlphaTrianglePipelineState);
            DisposeIfSet(this.screenLinePipelineState);
            DisposeIfSet(this.screenTrianglePipelineState);
            DisposeIfSet(this.multiplyLinePipelineState);
            DisposeIfSet(this.multiplyTrianglePipelineState);
            DisposeIfSet(this.batchTrianglePipelineState);
            DisposeIfSet(this.batchLinePipelineState);
            DisposeIfSet(this.rootSignature);
            ReleaseBackBuffers();
            DisposeIfSet(this.swapChain);
            DisposeIfSet(this.srvHeap);
            DisposeIfSet(this.rtvHeap);
            DisposeIfSet(this.commandList);
            for (int i = 0; i < this.commandAllocators.Length; i++)
            {
                DisposeIfSet(this.commandAllocators[i]);
                this.commandAllocators[i] = default;
            }

            DisposeIfSet(this.fence);
            this.fenceEvent?.Dispose();
            DisposeIfSet(this.commandQueue);
            DisposeIfSet(this.device);
            DisposeIfSet(this.factory);
        }

        [StructLayout(LayoutKind.Sequential)]
        private readonly struct D3D12Vertex
        {
            public readonly float X;
            public readonly float Y;
            public readonly float U;
            public readonly float V;
            public readonly float R;
            public readonly float G;
            public readonly float B;
            public readonly float A;
            public D3D12Vertex(float x, float y, float u, float v, VertexColor color)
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
        private readonly record struct D3D12RenderEffectPipeline(ComPtr<ID3D12PipelineState> TrianglePipelineState, ComPtr<ID3D12PipelineState> LinePipelineState);
        private readonly record struct DeferredResourceRelease(ComPtr<ID3D12Resource> Resource, ulong FenceValue, int Srv, int Rtv, int Uav = -1, Action Release = null);
        private readonly record struct TextureRegion(float OffsetX, float OffsetY, float ScaleX, float ScaleY, float TexelX, float TexelY);

        internal sealed class D3D12Texture : IDisposable
        {
            internal ComPtr<ID3D12Resource> Depth;
            internal D3D12GraphicsDriver Owner => driver;
            private readonly D3D12GraphicsDriver driver;
            private bool disposed;
            public D3D12Texture(D3D12GraphicsDriver driver, ComPtr<ID3D12Resource> resource, int width, int height, bool isRenderTarget, DxgiFormat format, bool isCompressed, ResourceStates state)
            {
                this.driver = driver;
                Resource = resource;
                Width = width;
                Height = height;
                IsRenderTarget = isRenderTarget;
                Format = format;
                IsCompressed = isCompressed;
                State = state;
            }

            public ComPtr<ID3D12Resource> Resource { get; private set; }
            public ComPtr<ID3D12Resource> MultisampleColor;
            public int Width { get; }
            public int Height { get; }
            public bool IsRenderTarget { get; }
            public DxgiFormat Format { get; }
            public bool IsCompressed { get; }
            public ResourceStates State { get; set; }
            public int SrvIndex { get; set; } = -1;
            public int RtvIndex { get; set; } = -1;
            public int UavIndex { get; set; } = -1;
            public GpuDescriptorHandle Uav { get; set; }
            public CpuDescriptorHandle Rtv { get; set; }
            public GpuDescriptorHandle Srv { get; set; }
            public bool IsDisposed => this.disposed || !D3D12GraphicsDriver.HasHandle(Resource);

            public void Dispose()
            {
                if (this.disposed)
                {
                    return;
                }

                this.disposed = true;
                this.driver.DeleteTexture(this);
                Resource = default;
            }

            internal ComPtr<ID3D12Resource> ReleaseResource()
            {
                ComPtr<ID3D12Resource> resource = Resource;
                Resource = default;
                return resource;
            }
        }

        internal sealed class D3D12DeviceImage : DeviceImage
        {
            private readonly D3D12GraphicsDriver driver;
            private readonly bool ownsTexture;
            internal bool OwnsTexture => ownsTexture;
            public D3D12DeviceImage(D3D12GraphicsDriver driver, D3D12Texture texture, bool ownsTexture, int s, int t, int width, int height) : base(width, height)
            {
                this.driver = driver ?? throw new ArgumentNullException(nameof(driver));
                Texture = texture ?? throw new ArgumentNullException(nameof(texture));
                this.ownsTexture = ownsTexture;
                this.GraphicsDriver = driver;
                if (HasHandle(texture.MultisampleColor))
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

            public D3D12Texture Texture { get; private set; }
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
