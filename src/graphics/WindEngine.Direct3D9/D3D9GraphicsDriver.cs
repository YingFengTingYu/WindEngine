using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using WindEngine.DirectX9;
using Format = WindEngine.DirectX9.Format;

namespace WindEngine
{
    internal enum D3D9PrimitiveType
    {
        Triangles,
        Lines
    }

    [Flags]
    internal enum D3D9BatchEffects
    {
        None = 0,
        MirrorVertically = 1,
        MirrorHorizontally = 2
    }

    public unsafe sealed partial class D3D9GraphicsDriver : IGraphicsDriver, Assets.IAssetTextureDriver, IMultisampleRenderTargetDriver
    {
        public bool SupportsRenderEffects => this.device != null && this.device.Capabilities.PixelShaderVersion.Major >= 2 && this.device.Capabilities.VertexShaderVersion.Major >= 2;
        public RenderContext Context => RenderDevice.Context;

        private const int MaxVertices = 16384;
        private const int MaxIndices = MaxVertices * 3 / 2;
        private const int DynamicVertexCapacity = MaxVertices * 8;
        private const int DynamicIndexCapacity = MaxIndices * 8;
        private const int DynamicPoolVertexCapacity = MaxVertices * 8;
        private const int D3derrOutofvideomemory = unchecked((int)0x8876017C);
        private static readonly VertexFormat d3D9VertexFormat = VertexFormat.PositionRhw | VertexFormat.Diffuse | VertexFormat.Texture1;
        private readonly IGraphicsDriverHost host;
        private readonly List<D3D9Texture> resettableTextures = new();
        private readonly D3D9Vertex[] vertices = new D3D9Vertex[MaxVertices];
        private readonly ushort[] indices = new ushort[MaxIndices];
        private readonly D3D9PoolVertex[] poolVertices = new D3D9PoolVertex[MaxIndices];
        private Direct3D direct3D;
        private Device device;
        private SwapChain presentationSwapChain;
        private PresentParameters presentParameters;
        private VertexShader renderEffectVertexShader;
        private PixelShader renderEffectPixelShader;
        private VertexDeclaration effectVertexDeclaration;
        private WindFxShader renderEffectVertexShaderDefinition;
        private WindFxShader renderEffectPixelShaderDefinition;
        private int[] renderEffectVertexConstantOffsets = [];
        private int[] renderEffectPixelConstantOffsets = [];
        private VertexBuffer dynamicVertexBuffer;
        private IndexBuffer dynamicIndexBuffer;
        private VertexBuffer dynamicPoolVertexBuffer;
        private int dynamicVertexOffset;
        private int dynamicIndexOffset;
        private int dynamicPoolVertexOffset;
        private int vertexCount;
        private int indexCount;
        private D3D9Texture currentTexture;
        private D3D9PrimitiveType currentPrimitiveType = D3D9PrimitiveType.Triangles;
        private int currentDrawMode;
        private RenderEffectPass activeRenderEffectPass;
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
        private D3D9DeviceImage whitePixel;
        private bool renderEffectShaderWarningLogged;
        private bool sceneBegun;
        private bool batchDeviceStateValid;
        private readonly RenderConstantCache vertexConstantCache = new();
        private readonly RenderConstantCache pixelConstantCache = new();
        private D3D9Texture appliedTexture;
        private bool appliedTextured;
        private bool appliedScissorStateValid;
        private bool appliedScissorEnabled;
        private Rect appliedScissorRect;
        private bool disposed;
        private readonly HashSet<Format> sampledFormats = new();
        private Caps9 textureCaps;
        public int MaxColorTargets => Math.Max(1, (int)this.textureCaps.NumSimultaneousRTs);
        private int boundColorTargets = 1;
        private IReadOnlyDictionary<string, Image> effectTextures;
        private (string Name, int Slot, bool DrawTexture)[] effectSamplers = [];
        public D3D9GraphicsDriver(IGraphicsDriverHost host)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            RenderDevice = new D3D9RenderDevice(this);
            CreateDevice();
            foreach (var format in new[] { Format.A8B8G8R8, Format.A8R8G8B8, Format.A4R4G4B4, Format.R5G6B5, Format.A1R5G5B5, Format.Dxt1, Format.Dxt3, Format.Dxt5 })
                if (D3D9Compat.SupportsFilteredTexture(direct3D.Handle, format)) sampledFormats.Add(format);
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

        internal bool SupportsWindFxRenderEffects
        {
            get
            {
                if (this.device == null || this.effectVertexDeclaration == null)
                {
                    return false;
                }

                Capabilities capabilities = this.device.Capabilities;
                return capabilities.VertexShaderVersion.Major >= 2 && capabilities.PixelShaderVersion.Major >= 2;
            }
        }

        internal bool SupportsRenderEffectShaderProfile(WindFxShaderStage stage, string profile)
        {
            if (this.device == null || string.IsNullOrWhiteSpace(profile))
            {
                return false;
            }

            Capabilities capabilities = this.device.Capabilities;
            if (stage == WindFxShaderStage.Vertex)
            {
                return profile.Equals("vs_2_0", StringComparison.OrdinalIgnoreCase) && capabilities.VertexShaderVersion.Major >= 2;
            }

            if (stage != WindFxShaderStage.Fragment || capabilities.PixelShaderVersion.Major < 2)
            {
                return false;
            }

            return profile.Equals("ps_2_a", StringComparison.OrdinalIgnoreCase) || profile.Equals("ps_2_b", StringComparison.OrdinalIgnoreCase) || (profile.Equals("ps_3_0", StringComparison.OrdinalIgnoreCase) && capabilities.PixelShaderVersion.Major >= 3);
        }

        private bool IsScreenTarget => this.currentContext.IsScreen;

        public void Present()
        {
            if (this.disposed || this.presentationSwapChain == null)
            {
                return;
            }

            Flush();
            ResolveMultisampleTarget();
            EndSceneIfNeeded();
            this.presentationSwapChain.Present();
        }

        internal void InvokeOnD3D9Thread(Action action)
        {
            this.host.InvokeOnRenderThread(action);
        }

        internal T InvokeOnD3D9Thread<T>(Func<T> action)
        {
            return this.host.InvokeOnRenderThread(action);
        }

        public void OnClientSizeChanged()
        {
            if (!this.host.IsRenderThread)
            {
                InvokeOnD3D9Thread(OnClientSizeChanged);
                return;
            }

            if (this.disposed || this.device == null)
            {
                return;
            }

            Flush();
            EndSceneIfNeeded();
            int backBufferWidth = Math.Max(1, this.host.BackBufferWidth);
            int backBufferHeight = Math.Max(1, this.host.BackBufferHeight);
            if (this.presentParameters.BackBufferWidth == backBufferWidth && this.presentParameters.BackBufferHeight == backBufferHeight)
            {
                BindCurrentRenderTarget();
                return;
            }

            // Keep the device alive so borderless fullscreen changes do not flush managed textures or
            // force every default-pool render target through a synchronous GPU readback and restore.
            ReplacePresentationSwapChain();
            this.cachedBatchClipValid = false;
            InvalidateBatchDeviceState();
            this.appliedScissorStateValid = false;
            BindCurrentRenderTarget();
        }

        public DeviceImage CreateImage(int width, int height)
        {
            D3D9Texture texture = CreateNativeTexture(width, height, false);
            return new D3D9DeviceImage(this, texture, true, 0, 0, width, height);
        }

        public DeviceImage CreateImage(ReadOnlySpan<ushort> pixels, int width, int height, PixelFormat format)
        {
            byte[] rgba = Assets.AssetTextureUpload.ExpandPackedPixels(pixels, width, height, format);
            D3D9DeviceImage image = (D3D9DeviceImage)CreateImage(width, height);
            try
            {
                UploadTextureData(image.Texture, 0, 0, width, height, rgba);
                return image;
            }
            catch { image.Dispose(); throw; }
        }

        public DeviceImage CreateRenderTarget(int width, int height)
        {
            D3D9Texture texture = CreateNativeTexture(width, height, true);
            return new D3D9DeviceImage(this, texture, true, 0, 0, width, height);
        }

        public Image CreateImage(Image parent, int s, int t, int width, int height)
        {
            return new Image(parent, s, t, width, height);
        }

        public DeviceImage CreateImageFromNativeTexture(object nativeTexture, int s, int t, int width, int height)
        {
            if (nativeTexture is not D3D9Texture texture)
            {
                throw new ArgumentException("Expected a D3D9 texture.", nameof(nativeTexture));
            }

            return new D3D9DeviceImage(this, texture, false, s, t, width, height);
        }

        public DeviceImage CreateImageFromNativeRenderTarget(object nativeRenderTarget)
        {
            if (nativeRenderTarget is not D3D9Texture texture || !texture.IsRenderTarget)
            {
                throw new ArgumentException("Expected a D3D9 render target texture.", nameof(nativeRenderTarget));
            }

            return new D3D9DeviceImage(this, texture, false, 0, 0, texture.Width, texture.Height);
        }

        public DeviceImage CreateImageCopy(Image image)
        {
            if (Assets.AssetImage.TryCopy(this, image, out var assetCopy)) return assetCopy;
            D3D9Texture source = GetTexture(image);
            D3D9DeviceImage copy = (D3D9DeviceImage)CreateImage(source.Width, source.Height);
            int[] data = new int[source.Width * source.Height];
            GetImageData(image, data);
            SetImageData(copy, data);
            return copy;
        }

        public void GetImageData(Image image, int[] data)
        {
            if (Assets.AssetImage.Read(this, image, data)) return;
            D3D9Texture texture = GetTexture(image);
            byte[] bgra = ReadTextureBgra(texture);
            int pixelCount = Math.Min(data.Length, texture.Width * texture.Height);
            for (int i = 0, src = 0; i < pixelCount; i++, src += 4)
            {
                data[i] = bgra[src + 2] | (bgra[src + 1] << 8) | (bgra[src] << 16) | (bgra[src + 3] << 24);
            }
        }

        public void SetImageData(Image image, int[] data)
        {
            if (Assets.AssetImage.Write(this, image, null, data)) return;
            D3D9Texture texture = GetTexture(image);
            byte[] bgra = ConvertPackedAbgrToBgra(data, texture.Width, texture.Height);
            UploadTextureBgra(texture, 0, 0, texture.Width, texture.Height, bgra);
        }

        public void SetImageData(Image image, Rect? destination, Array data)
        {
            if (Assets.AssetImage.Write(this, image, destination, data)) return;
            D3D9Texture texture = GetTexture(image);
            Rect rect = destination ?? new Rect(0, 0, texture.Width, texture.Height);
            if (rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            byte[] bgra = data switch
            {
                int[] ints => ConvertPackedAbgrToBgra(ints, rect.Width, rect.Height),
                ushort[] ushorts => ConvertRgbaToBgra(ConvertRgb565ToRgba(ushorts, rect.Width, rect.Height)),
                byte[] bytes => ConvertRgbaToBgra(ImagePixels.GetRgbaBytes(bytes, rect.Width, rect.Height)),
                _ => throw new NotSupportedException($"Unsupported texture data type: {data.GetType().FullName}")
            };
            UploadTextureBgra(texture, rect.X, rect.Y, rect.Width, rect.Height, bgra);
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
            EnsureScene();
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
            ResolveMultisampleTarget();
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
            Flush();
            if (!startSpriteBatch || graphics == null)
            {
                return;
            }

            Transform2D? transform = GetCurrentTransform();
            SetScissorState(false, default);
            BeginFrame((int)graphics.DrawMode, RenderSortMode.Deferred, RenderRasterizerMode.Default, transform);
        }

        internal D3D9Texture CreateNativeTexture(int width, int height, bool renderTarget)
        {
            if (!this.host.IsRenderThread)
            {
                return InvokeOnD3D9Thread(() => CreateNativeTexture(width, height, renderTarget));
            }

            width = Math.Max(1, width);
            height = Math.Max(1, height);
            const Format preferredFormat = Format.A8R8G8B8;
            Format format = preferredFormat;
            Texture texture;
            try
            {
                texture = CreateD3DTexture(width, height, renderTarget, preferredFormat);
            }
            catch (D3D9Exception ex) when (!renderTarget && IsFallbackTextureAllocationFailure(ex))
            {
                format = Format.A4R4G4B4;
                texture = CreateD3DTexture(width, height, false, format);
            }

            D3D9Texture result = new(this, texture, width, height, renderTarget, format, renderTarget ? Pool.Default : Pool.Managed);
            if (renderTarget)
            {
                this.resettableTextures.Add(result);
            }

            return result;
        }

        private Texture CreateD3DTexture(int width, int height, bool renderTarget, Format format, Pool pool = Pool.Managed)
        {
            return new Texture(this.device, width, height, 1, renderTarget ? Usage.RenderTarget : 0, format, renderTarget ? Pool.Default : pool);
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

        private static Format AssetFormat(string encoding) => encoding switch
        {
            "rgba8888" => Format.A8B8G8R8, "bgra8888" => Format.A8R8G8B8, "argb4444" => Format.A4R4G4B4,
            "argb1555" => Format.A1R5G5B5, "bc2" => Format.Dxt3,
            "rgb565" => Format.R5G6B5, "bc1" => Format.Dxt1, "bc3" => Format.Dxt5, _ => Format.Unknown
        };

        public int MaxAssetTextureWidth => (int)textureCaps.MaxTextureWidth;
        public int MaxAssetTextureHeight => (int)textureCaps.MaxTextureHeight;

        public bool SupportsAssetTexture(string encoding, IReadOnlyList<Assets.AssetMip> mips)
        {
            if (mips.Count == 0 || !sampledFormats.Contains(AssetFormat(encoding))) return false;
            var top = mips[0];
            if (top.Width > MaxAssetTextureWidth || top.Height > MaxAssetTextureHeight) return false;
            if (mips.Count > 1 && ((textureCaps.TextureCaps & 0x4000) == 0 || (textureCaps.TextureFilterCaps & 0x30000) == 0)) return false; // D3DPTEXTURECAPS_MIPMAP
            if ((textureCaps.TextureCaps & 2) != 0 &&
                (!System.Numerics.BitOperations.IsPow2((uint)top.Width) || !System.Numerics.BitOperations.IsPow2((uint)top.Height)) &&
                (mips.Count > 1 || encoding is "bc1" or "bc2" or "bc3" || (textureCaps.TextureCaps & 0x100) == 0)) return false;
            return encoding is not ("bc1" or "bc2" or "bc3") || ((top.Width | top.Height) & 3) == 0;
        }

        public DeviceImage CreateAssetTexture(string encoding, IReadOnlyList<Assets.AssetMip> mips, ReadOnlyMemory<byte> data)
        {
            if (!host.IsRenderThread) return InvokeOnD3D9Thread(() => CreateAssetTexture(encoding, mips, data));
            if (!SupportsAssetTexture(encoding, mips)) throw new NotSupportedException(encoding);
            var first = mips[0];
            Format format = AssetFormat(encoding);
            var resource = new Texture(device, first.Width, first.Height, mips.Count, 0, format, Pool.Managed);
            var texture = new D3D9Texture(this, resource, first.Width, first.Height, false, format, Pool.Managed);
            try
            {
                for (int i = 0; i < mips.Count; i++)
                {
                    var mip = mips[i];
                    var source = data.Span.Slice(checked((int)mip.Offset), mip.Length);
                    int rows = format is Format.Dxt1 or Format.Dxt3 or Format.Dxt5 ? (mip.Height + 3) / 4 : mip.Height;
                    int pitch = Assets.AssetTextureCodec.Pitch(encoding, mip.Width);
                    if (mip.RowPitch != pitch || source.Length != checked(rows * pitch)) throw new InvalidDataException("Invalid D3D9 texture layout.");
                    var locked = resource.LockRectangle(i, LockFlags.None);
                    try
                    {
                        if (locked.Pitch < pitch) throw new InvalidDataException("Invalid D3D9 locked pitch.");
                        for (int row = 0; row < rows; row++)
                            source.Slice(row * pitch, pitch).CopyTo(new Span<byte>((byte*)locked.DataPointer + row * locked.Pitch, pitch));
                    }
                    finally { resource.UnlockRectangle(i); }
                }
                return new D3D9DeviceImage(this, texture, true, 0, 0, first.Width, first.Height);
            }
            catch { texture.Dispose(); throw; }
        }

        private static bool IsFallbackTextureAllocationFailure(D3D9Exception exception)
        {
            return exception.HResult == D3derrOutofvideomemory;
        }

        internal void UploadTextureData(D3D9Texture texture, int x, int y, int width, int height, ReadOnlySpan<byte> rgba)
        {
            UploadTextureBgra(texture, x, y, width, height, ConvertRgbaToBgra(rgba, width, height));
        }

        internal void UploadTextureBgra(D3D9Texture texture, int x, int y, int width, int height, ReadOnlySpan<byte> bgra)
        {
            if (texture?.MultisampleColor != null)
                throw new NotSupportedException("Draw into a multisampled scene target to change its pixels.");
            if (texture == null || texture.IsDisposed || width <= 0 || height <= 0)
            {
                return;
            }

            int byteCount = checked(width * height * 4);
            if (bgra.Length < byteCount)
            {
                throw new ArgumentException("Texture upload buffer is smaller than the destination region.", nameof(bgra));
            }

            if (!this.host.IsRenderThread)
            {
                byte[] copy = bgra[..byteCount].ToArray();
                InvokeOnD3D9Thread(() => UploadTextureBgra(texture, x, y, width, height, copy));
                return;
            }

            Flush();
            if (texture.Format is Format.Dxt1 or Format.Dxt3 or Format.Dxt5 or Format.R5G6B5 or Format.A1R5G5B5)
            {
                // Mutable sprite edits keep the existing image handle (and its atlas children).
                // Promote once, preserving pixels outside a partial edit.
                var promoted = CreateNativeTexture(texture.Width, texture.Height, false);
                try
                {
                    if (x != 0 || y != 0 || width != texture.Width || height != texture.Height)
                        UploadTextureBgra(promoted, 0, 0, texture.Width, texture.Height, ReadLockableTextureBgra(texture));
                    UploadTextureBgra(promoted, x, y, width, height, bgra);
                    texture.ReleaseDeviceTexture().Dispose();
                    texture.ReplaceDeviceTexture(promoted.ReleaseDeviceTexture());
                    texture.Format = promoted.Format;
                    InvalidateBatchDeviceState();
                }
                finally { promoted.Dispose(); }
                return;
            }
            using Surface uploadSurface = texture.Pool == Pool.Default ? Surface.CreateOffscreenPlain(this.device, width, height, texture.Format, Pool.SystemMemory) : null;
            Surface writableSurface = uploadSurface;
            Texture writableTexture = texture.Texture;
            RawRectangle rect = new(x, y, x + width, y + height);
            if (uploadSurface != null)
            {
                writableTexture = null;
                rect = new RawRectangle(0, 0, width, height);
            }

            DataRectangle locked = writableTexture != null ? writableTexture.LockRectangle(0, rect, LockFlags.None) : writableSurface.LockRectangle(LockFlags.None);
            try
            {
                fixed (byte* source = bgra)
                {
                    switch (texture.Format)
                    {
                        case Format.A8B8G8R8:
                            CopyRgba8888ToLockedArgb8888Texture(source, locked, width, height);
                            break;
                        case Format.A8R8G8B8:
                            CopyBgra8888ToLockedTexture(source, locked, width, height);
                            break;
                        case Format.A4R4G4B4:
                            CopyBgra8888ToLockedArgb4444Texture(source, locked, width, height);
                            break;
                        default:
                            throw new NotSupportedException($"Unsupported D3D9 texture format: {texture.Format}.");
                    }
                }
            }
            finally
            {
                if (writableTexture != null)
                {
                    writableTexture.UnlockRectangle(0);
                }
                else
                {
                    writableSurface.UnlockRectangle();
                }
            }

            if (uploadSurface != null)
            {
                using Surface destination = texture.Texture.GetSurfaceLevel(0);
                this.device.UpdateSurface(uploadSurface, destination, x, y);
            }
        }

        internal void SetCurrentContext(HRenderContext context)
        {
            if (!this.host.IsRenderThread)
            {
                DispatchSetCurrentContext(context);
                return;
            }

            if (this.currentContext == context)
            {
                return;
            }

            Flush();
            ResolveMultisampleTarget();
            this.currentContext = context;
            D3D9Texture target = context.IsScreen ? null : GetTexture(context.Image);
            this.multisampleTarget = target?.MultisampleColor != null ? target : null;
            this.currentTransform = GetCurrentTransform();
            this.currentTransformStackVersion = Context.TransformStackVersion;
            this.cachedBatchClipValid = false;
            BindCurrentRenderTarget();
            this.appliedScissorStateValid = false;
        }

        // Construct callbacks only when a caller needs to switch threads.
        private void DispatchSetCurrentContext(HRenderContext context) =>
            InvokeOnD3D9Thread(() => SetCurrentContext(context));

        private void DispatchClear(Color color) => InvokeOnD3D9Thread(() => Clear(color));
        private void DispatchClearRect(Rect rect) => InvokeOnD3D9Thread(() => ClearRect(rect));

        internal void Clear(Color color)
        {
            if (!this.host.IsRenderThread)
            {
                DispatchClear(color);
                return;
            }

            EnsureScene();
            Flush();
            this.device.Clear(ClearFlags.Target, ToRawColor(color), 0.0f, 0);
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

            EnsureScene();
            Flush();
            bool oldScissor = this.currentScissorEnabled;
            Rect oldRect = this.currentScissorRect;
            ApplyScissor(true, rect);
            this.device.Clear(ClearFlags.Target, new RawColorBGRA(0, 0, 0, 0), 0.0f, 0);
            ApplyScissor(oldScissor, oldRect);
        }

        internal bool ConfigureBatch(D3D9PrimitiveType primitiveType, Image textureImage, int drawMode, Rect? clipRect, float offsetX, float offsetY)
        {
            D3D9Texture texture = textureImage == null ? null : GetTexture(textureImage);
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
                    scissorRect = D3D9RenderDevice.GetDeviceClipRect(Context, sourceClip, target, this.currentTransform);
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
                InvalidateBatchDeviceState();
            }

            // These values are consumed while producing vertices, so changing them does not
            // require submitting vertices that already contain the previous values.
            this.currentAdditive = additive;
            return !scissorEnabled || !scissorRect.IsEmpty();
        }

        internal void AddQuad(Image image, FRect destination, Rect source, Color color, bool extraOffset, bool sourceOffsetsUsed, D3D9BatchEffects effects, bool additive, Transform2D? localTransform = null, Vector2 center = default)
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

            bool mirrorX = (effects & D3D9BatchEffects.MirrorHorizontally) != 0;
            bool mirrorY = (effects & D3D9BatchEffects.MirrorVertically) != 0;
            float u1 = (sx + (mirrorX ? source.Width : 0)) / image.TextureWidth * image.InvScale;
            float u2 = (sx + (mirrorX ? 0 : source.Width)) / image.TextureWidth * image.InvScale;
            float v1 = (sy + (mirrorY ? source.Height : 0)) / image.TextureHeight * image.InvScale;
            float v2 = (sy + (mirrorY ? 0 : source.Height)) / image.TextureHeight * image.InvScale;
            VertexColor vertexColor = ToVertexColor(color, additive);
            EnsureVertexCapacity(4, 6);
            int baseVertex = this.vertexCount;
            AddTexturedVertex((float)destination.X, (float)destination.Y, u1, v1, vertexColor, localTransform, center);
            AddTexturedVertex((float)(destination.X + destination.Width), (float)destination.Y, u2, v1, vertexColor, localTransform, center);
            AddTexturedVertex((float)destination.X, (float)(destination.Y + destination.Height), u1, v2, vertexColor, localTransform, center);
            AddTexturedVertex((float)(destination.X + destination.Width), (float)(destination.Y + destination.Height), u2, v2, vertexColor, localTransform, center);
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
                AddTexturedVertex(vertex.X, vertex.Y, vertex.U, vertex.V, color);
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
                AddTexturedVertex(vertex.X, vertex.Y, vertex.U, vertex.V, color);
            }

            AddQuadIndices(baseVertex);
        }

        internal void AddColorVertex(float x, float y, Color color, bool halfPixelOffset = false)
        {
            bool indexed = this.currentPrimitiveType == D3D9PrimitiveType.Triangles;
            EnsureVertexCapacity(1, indexed ? 1 : 0);
            int vertexIndex = this.vertexCount;
            VertexColor vertexColor = ToVertexColor(color, this.currentAdditive);
            AddVertex(x, y, 0f, 0f, vertexColor, halfPixelOffset);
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

        internal D3D9DeviceImage GetWhitePixelImage()
        {
            if (this.whitePixel != null && !this.whitePixel.IsDisposed)
            {
                return this.whitePixel;
            }

            this.whitePixel = (D3D9DeviceImage)CreateImage(1, 1);
            UploadTextureData(this.whitePixel.Texture, 0, 0, 1, 1, new byte[] { 255, 255, 255, 255 });
            return this.whitePixel;
        }

        internal void SetRenderEffectState(RenderEffectPass pass, in RenderEffectParameterSnapshot parameters, HRenderContext context)
        {
            Flush();
            this.activeRenderEffectPass = pass;
            this.effectTextures = pass?.NamedTextures;
            this.activeRenderEffectParameters = parameters;
            this.activeRenderEffectContext = context;
        }

        internal bool EnsureRenderEffectShaders(WindFxShader vertexShader, WindFxShader preferredPixelShader, IReadOnlyList<WindFxShader> pixelVariants)
        {
            if (!this.host.IsRenderThread)
            {
                return InvokeOnD3D9Thread(() => EnsureRenderEffectShaders(vertexShader, preferredPixelShader, pixelVariants));
            }

            if (!SupportsWindFxRenderEffects || vertexShader == null || preferredPixelShader == null)
            {
                return false;
            }

            if (ReferenceEquals(this.renderEffectVertexShaderDefinition, vertexShader) && ReferenceEquals(this.renderEffectPixelShaderDefinition, preferredPixelShader) && CanDrawRenderEffect())
            {
                return true;
            }

            Flush();
            DisposeRenderEffectShaders();
            try
            {
                this.renderEffectVertexShader = CreateVertexShader(vertexShader.Data.ToArray());
                this.renderEffectVertexShaderDefinition = vertexShader;
                this.renderEffectVertexConstantOffsets = BuildRenderEffectConstantOffsets(vertexShader);
            }
            catch (D3D9Exception exception)
            {
                Debug.Log(DebugType.Warn, $"[D3D9] Failed to create render-effect {vertexShader.Profile} vertex shader from WindFX: {exception.Message}");
                return false;
            }

            if (TryCreateRenderEffectPixelShader(preferredPixelShader))
            {
                return true;
            }

            foreach (WindFxShader candidate in pixelVariants)
            {
                if (!ReferenceEquals(candidate, preferredPixelShader) && TryCreateRenderEffectPixelShader(candidate))
                {
                    return true;
                }
            }

            Debug.Log(DebugType.Warn, "[D3D9] Failed to create any compatible render-effect pixel shader from WindFX; using fallback rendering.");
            DisposeRenderEffectShaders();
            return false;
        }

        private bool TryCreateRenderEffectPixelShader(WindFxShader shader)
        {
            if (shader == null || shader.CodeKind != WindFxShaderCodeKind.Binary || shader.Stage != WindFxShaderStage.Fragment || !shader.Backend.Equals("d3d9", StringComparison.OrdinalIgnoreCase) || !shader.Format.Equals("d3d9-bytecode", StringComparison.OrdinalIgnoreCase) || !SupportsRenderEffectShaderProfile(shader.Stage, shader.Profile))
            {
                return false;
            }

            try
            {
                this.renderEffectPixelShader = CreatePixelShader(shader.Data.ToArray());
                this.renderEffectPixelShaderDefinition = shader;
                effectSamplers = ReadEffectSamplers(shader);
                this.renderEffectPixelConstantOffsets = BuildRenderEffectConstantOffsets(shader);
                Debug.Log(DebugType.Info, $"[D3D9] Loaded render-effect {this.renderEffectVertexShaderDefinition.Profile}/{shader.Profile} shaders from WindFX.");
                return true;
            }
            catch (D3D9Exception)
            {
                return false;
            }
        }

        private static (string Name, int Slot, bool DrawTexture)[] ReadEffectSamplers(WindFxShader shader)
        {
            // FXC combines Slang's sampler and texture into a D3D9 register. Its final
            // register may differ from both logical bindings in Slang reflection.
            var data = shader.Data.Span;
            int start = data.IndexOf("CTAB"u8);
            List<(string, int, bool)> samplers = [];
            if (start >= 0 && data.Length - start >= 32)
            {
                var table = data[(start + 4)..];
                int count = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(table[12..]);
                int offset = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(table[16..]);
                if (offset >= 0 && count >= 0 && offset + (long)count * 20 <= table.Length)
                {
                    for (int i = 0; i < count; i++)
                    {
                        var entry = table[(offset + i * 20)..];
                        int nameOffset = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(entry);
                        int registerSet = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(entry[4..]);
                        int slot = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(entry[6..]);
                        if (registerSet != 3 || slot >= 16 || (uint)nameOffset >= (uint)table.Length) continue;
                        int end = table[nameOffset..].IndexOf((byte)0);
                        if (end < 0) continue;
                        string name = System.Text.Encoding.UTF8.GetString(table.Slice(nameOffset, end));
                        bool drawTexture = slot == 0;
                        foreach (var p in shader.Parameters)
                        {
                            if (p.Type != WindFxParameterType.Texture || !name.StartsWith(p.Name + "_sampler", StringComparison.Ordinal)) continue;
                            name = p.Name;
                            drawTexture = p.Binding <= 0;
                            break;
                        }
                        samplers.Add((name, slot, drawTexture));
                    }
                }
            }
            if (samplers.Count == 0)
                foreach (var p in shader.Parameters)
                    if (p.Type == WindFxParameterType.Texture && p.Binding is >= 0 and < 16) samplers.Add((p.Name, p.Binding, p.Binding == 0));
            return samplers.ToArray();
        }

        private bool CanDrawRenderEffect()
        {
            return this.renderEffectVertexShader != null && this.renderEffectPixelShader != null && this.effectVertexDeclaration != null;
        }

        private void LogRenderEffectShaderUnavailable()
        {
            if (this.renderEffectShaderWarningLogged)
            {
                return;
            }

            this.renderEffectShaderWarningLogged = true;
            Version vertexShaderVersion = this.device?.Capabilities.VertexShaderVersion ?? new Version(0, 0);
            Version pixelShaderVersion = this.device?.Capabilities.PixelShaderVersion ?? new Version(0, 0);
            Debug.Log(DebugType.Warn, $"[D3D9] Render-effect shaders are unavailable (VS {vertexShaderVersion}, PS {pixelShaderVersion}); using fallback rendering.");
        }

        internal D3D9Texture GetTexture(Image image)
        {
            Image renderSource = image?.GetRenderSource();
            if (renderSource is D3D9DeviceImage deviceImage && deviceImage.Texture != null)
            {
                return deviceImage.Texture;
            }

            if (renderSource is MemoryImage memoryImage && memoryImage.Bits != null)
            {
                // Additive blending is encoded in each vertex's alpha, so both draw modes use
                // identical texels and can share one native texture.
                MemoryImageRenderData renderData = memoryImage.GetRenderData(false);
                if (renderData.NativeData is D3D9Texture cachedTexture && !cachedTexture.IsDisposed && !renderData.IsStale)
                {
                    return cachedTexture;
                }

                D3D9Texture texture = CreateNativeTexture(memoryImage.TextureWidth, memoryImage.TextureHeight, false);
                UploadTextureBgra(texture, 0, 0, texture.Width, texture.Height, ConvertPackedArgbToBgra(memoryImage.Bits, texture.Width, texture.Height));
                renderData.NativeData = texture;
                renderData.MarkCurrent();
                return texture;
            }

            throw new ArgumentException("Expected a D3D9 device image or memory image with bits.", nameof(image));
        }

        internal void DeleteTexture(D3D9Texture texture)
        {
            if (!this.host.IsRenderThread)
            {
                InvokeOnD3D9Thread(() => DeleteTexture(texture));
                return;
            }

            if (texture == null)
            {
                return;
            }

            if (!this.disposed)
            {
                Flush();
                EndMeshState();
                if (currentContext.ContainsNativeTarget(texture))
                {
                    RenderDevice.SetCurrentContext(HRenderContext.Screen);
                }
                this.device.SetTexture(0, null);
                this.device.SetTexture(1, null);
                InvalidateBatchDeviceState();
                if (ReferenceEquals(this.currentTexture, texture)) this.currentTexture = null;
            }
            if (texture.IsRenderTarget)
            {
                this.resettableTextures.Remove(texture);
                ReleaseTargetDepth(texture);
                texture.MultisampleColor?.Dispose();
                texture.MultisampleColor = null;
            }

            texture.ReleaseDeviceTexture()?.Dispose();
        }

        private void CreateDevice()
        {
            this.direct3D = new Direct3D();
            this.presentParameters = CreatePresentParameters();
            CreateFlags flags = CreateFlags.HardwareVertexProcessing;
            try
            {
                this.device = new Device(this.direct3D, 0, DeviceType.Hardware, this.host.WindowHandle, flags, this.presentParameters);
                hardwareVertexProcessing = true;
            }
            catch (D3D9Exception)
            {
                this.device = new Device(this.direct3D, 0, DeviceType.Hardware, this.host.WindowHandle, CreateFlags.SoftwareVertexProcessing, this.presentParameters);
            }

            this.presentationSwapChain = this.device.CreateAdditionalSwapChain(this.presentParameters);
            InitializeDynamicVertexBuffers();
            InitializeShaderResources();
            D3D9Compat.Check(D3D9Compat.GetDeviceCaps(device.Handle, ref textureCaps), "GetDeviceCaps");
            InitializeDeviceState();
            BindCurrentRenderTarget();
            // 无纹理特效也需要备用纹理，避免在提交绘制时上传纹理并重入当前批次。
            GetWhitePixelImage();
        }

        private PresentParameters CreatePresentParameters()
        {
            return new PresentParameters
            {
                BackBufferWidth = Math.Max(1, this.host.BackBufferWidth),
                BackBufferHeight = Math.Max(1, this.host.BackBufferHeight),
                BackBufferFormat = Format.Unknown,
                BackBufferCount = 1,
                DeviceWindowHandle = this.host.WindowHandle,
                Windowed = true,
                SwapEffect = SwapEffect.Discard,
                PresentationInterval = this.host.VerticalSync ? PresentInterval.One : PresentInterval.Immediate
            };
        }

        private void ReplacePresentationSwapChain()
        {
            PresentParameters newPresentParameters = CreatePresentParameters();
            SwapChain newSwapChain = this.device.CreateAdditionalSwapChain(newPresentParameters);
            UnbindDepth();
            this.screenDepth?.Dispose();
            this.screenDepth = null;
            using (Surface implicitBackBuffer = this.device.GetBackBuffer(0, 0))
            {
                this.device.SetRenderTarget(0, implicitBackBuffer);
            }

            this.presentationSwapChain?.Dispose();
            this.presentationSwapChain = newSwapChain;
            this.presentParameters = newPresentParameters;
        }

        private ResettableTextureState[] PreserveResettableTextures()
        {
            if (this.resettableTextures.Count == 0)
            {
                return Array.Empty<ResettableTextureState>();
            }

            List<ResettableTextureState> states = new(this.resettableTextures.Count);
            foreach (D3D9Texture texture in this.resettableTextures.ToArray())
            {
                if (texture == null || texture.IsDeviceTextureDisposed)
                {
                    continue;
                }

                byte[] bgra = TryReadRenderTargetBgra(texture);
                states.Add(new ResettableTextureState(texture, bgra));
            }

            return states.ToArray();
        }

        private byte[] TryReadRenderTargetBgra(D3D9Texture texture)
        {
            try
            {
                using Surface source = texture.Texture.GetSurfaceLevel(0);
                using Surface destination = Surface.CreateOffscreenPlain(this.device, texture.Width, texture.Height, Format.A8R8G8B8, Pool.SystemMemory);
                this.device.GetRenderTargetData(source, destination);
                return ReadSurfaceBgra(destination, texture.Width, texture.Height);
            }
            catch (D3D9Exception ex)
            {
                Debug.Log(DebugType.Warn, $"[D3D9] Failed to preserve render target before device reset: {ex.Message}");
                return null;
            }
        }

        private void ReleaseDeviceReferences()
        {
            UnbindDepth();
            this.screenDepth?.Dispose();
            this.screenDepth = null;
            foreach (var target in this.resettableTextures) ReleaseTargetDepth(target);
            this.currentTexture = null;
            this.device.SetTexture(0, null);
            this.device.SetTexture(1, null);
            this.device.VertexShader = null;
            this.device.PixelShader = null;
            this.device.VertexDeclaration = null;
            this.device.SetStreamSource(0, null, 0, 0);
            this.device.SetIndices(null);
            DisposeDynamicVertexBuffers();
            using Surface backBuffer = this.device.GetBackBuffer(0, 0);
            this.device.SetRenderTarget(0, backBuffer);
            InvalidateBatchDeviceState();
            this.appliedScissorStateValid = false;
        }

        private void InitializeDynamicVertexBuffers()
        {
            DisposeDynamicVertexBuffers();
            this.dynamicVertexBuffer = this.device.CreateVertexBuffer(DynamicVertexCapacity * sizeof(D3D9Vertex), Usage.Dynamic | Usage.WriteOnly, Pool.Default);
            this.dynamicIndexBuffer = this.device.CreateIndexBuffer(DynamicIndexCapacity * sizeof(ushort), Usage.Dynamic | Usage.WriteOnly, Format.Index16, Pool.Default);
            this.dynamicPoolVertexBuffer = this.device.CreateVertexBuffer(DynamicPoolVertexCapacity * sizeof(D3D9PoolVertex), Usage.Dynamic | Usage.WriteOnly, Pool.Default);
            this.dynamicVertexOffset = 0;
            this.dynamicIndexOffset = 0;
            this.dynamicPoolVertexOffset = 0;
        }

        private void DisposeDynamicVertexBuffers()
        {
            this.dynamicVertexBuffer?.Dispose();
            this.dynamicIndexBuffer?.Dispose();
            this.dynamicPoolVertexBuffer?.Dispose();
            this.dynamicVertexBuffer = null;
            this.dynamicIndexBuffer = null;
            this.dynamicPoolVertexBuffer = null;
            this.dynamicVertexOffset = 0;
            this.dynamicIndexOffset = 0;
            this.dynamicPoolVertexOffset = 0;
        }

        private static void ReleaseResettableTextureResources(ReadOnlySpan<ResettableTextureState> states)
        {
            foreach (ResettableTextureState state in states)
            {
                state.Texture.ReleaseDeviceTexture()?.Dispose();
            }
        }

        private void RestoreResettableTextures(ReadOnlySpan<ResettableTextureState> states)
        {
            foreach (ResettableTextureState state in states)
            {
                Texture texture = CreateD3DTexture(state.Texture.Width, state.Texture.Height, true, state.Texture.Format);
                state.Texture.ReplaceDeviceTexture(texture);
                if (state.Bgra != null)
                {
                    TryRestoreRenderTargetBgra(state.Texture, state.Bgra);
                }
            }
        }

        private void TryRestoreRenderTargetBgra(D3D9Texture texture, byte[] bgra)
        {
            try
            {
                using Surface source = Surface.CreateOffscreenPlain(this.device, texture.Width, texture.Height, Format.A8R8G8B8, Pool.SystemMemory);
                DataRectangle locked = source.LockRectangle(LockFlags.None);
                try
                {
                    fixed (byte* sourceBgra = bgra)
                    {
                        CopyBgra8888ToLockedTexture(sourceBgra, locked, texture.Width, texture.Height);
                    }
                }
                finally
                {
                    source.UnlockRectangle();
                }

                using Surface destination = texture.Texture.GetSurfaceLevel(0);
                this.device.UpdateSurface(source, destination);
            }
            catch (D3D9Exception ex)
            {
                Debug.Log(DebugType.Warn, $"[D3D9] Failed to restore render target after device reset: {ex.Message}");
            }
        }

        private void InitializeDeviceState()
        {
            this.vertexConstantCache.Invalidate();
            this.pixelConstantCache.Invalidate();
            this.device.VertexFormat = d3D9VertexFormat;
            this.device.VertexShader = null;
            this.device.PixelShader = null;
            this.device.SetRenderState(RenderState.AlphaBlendEnable, true);
            this.device.SetRenderState(RenderState.SourceBlend, Blend.One);
            this.device.SetRenderState(RenderState.DestinationBlend, Blend.InverseSourceAlpha);
            this.device.SetRenderState(RenderState.BlendOperation, BlendOperation.Add);
            this.device.SetRenderState(RenderState.SeparateAlphaBlendEnable, true);
            this.device.SetRenderState(RenderState.SourceBlendAlpha, Blend.One);
            this.device.SetRenderState(RenderState.DestinationBlendAlpha, Blend.InverseSourceAlpha);
            this.device.SetRenderState(RenderState.BlendOperationAlpha, BlendOperation.Add);
            this.device.SetRenderState(RenderState.Lighting, false);
            this.device.SetRenderState(RenderState.ZEnable, false);
            this.device.SetRenderState(RenderState.CullMode, Cull.None);
            this.device.SetRenderState(RenderState.AlphaTestEnable, false);
            this.device.SetRenderState(RenderState.ScissorTestEnable, false);
            this.device.SetTextureStageState(0, TextureStage.ColorOperation, TextureOperation.Modulate);
            this.device.SetTextureStageState(0, TextureStage.ColorArg1, TextureArgument.Texture);
            this.device.SetTextureStageState(0, TextureStage.ColorArg2, TextureArgument.Diffuse);
            this.device.SetTextureStageState(0, TextureStage.AlphaOperation, TextureOperation.Modulate);
            this.device.SetTextureStageState(0, TextureStage.AlphaArg1, TextureArgument.Texture);
            this.device.SetTextureStageState(0, TextureStage.AlphaArg2, TextureArgument.Diffuse);
            this.device.SetTextureStageState(1, TextureStage.ColorOperation, TextureOperation.Disable);
            this.device.SetTextureStageState(1, TextureStage.AlphaOperation, TextureOperation.Disable);
            this.device.SetSamplerState(0, SamplerState.AddressU, TextureAddress.Clamp);
            this.device.SetSamplerState(0, SamplerState.AddressV, TextureAddress.Clamp);
            this.device.SetSamplerState(0, SamplerState.MinFilter, TextureFilter.Linear);
            this.device.SetSamplerState(0, SamplerState.MagFilter, TextureFilter.Linear);
            this.device.SetSamplerState(0, SamplerState.MipFilter, DefaultMipFilter);
            InvalidateBatchDeviceState();
            this.appliedScissorStateValid = true;
            this.appliedScissorEnabled = false;
            this.appliedScissorRect = default;
        }

        private void InitializeShaderResources()
        {
            DisposeShaderResources();
            this.effectVertexDeclaration = CreateEffectVertexDeclaration();
        }

        private void TryCreateShader(string name, Action create, bool logFailures = true)
        {
            try
            {
                create();
            }
            catch (D3D9Exception ex)
            {
                if (logFailures)
                {
                    Debug.Log(DebugType.Warn, $"[D3D9] Failed to create {name} shader resource: {ex.Message}");
                }
            }
        }

        private PixelShader CreatePixelShader(byte[] bytecode)
        {
            using ShaderBytecode shaderBytecode = new(bytecode);
            return new PixelShader(this.device, shaderBytecode);
        }

        private VertexShader CreateVertexShader(byte[] bytecode)
        {
            using ShaderBytecode shaderBytecode = new(bytecode);
            return new VertexShader(this.device, shaderBytecode);
        }

        private VertexDeclaration CreateEffectVertexDeclaration()
        {
            return new VertexDeclaration(this.device, new[] { new VertexElement(0, 0, DeclarationType.Float2, DeclarationMethod.Default, DeclarationUsage.Position, 0), new VertexElement(0, 8, DeclarationType.Float2, DeclarationMethod.Default, DeclarationUsage.TextureCoordinate, 0), new VertexElement(0, 16, DeclarationType.Color, DeclarationMethod.Default, DeclarationUsage.Color, 0), VertexElement.VertexDeclarationEnd });
        }

        private void DisposeShaderResources()
        {
            DisposeRenderEffectShaders();
            this.effectVertexDeclaration?.Dispose();
            this.effectVertexDeclaration = null;
        }

        private void DisposeRenderEffectShaders()
        {
            this.renderEffectVertexShader?.Dispose();
            this.renderEffectPixelShader?.Dispose();
            this.renderEffectVertexShader = null;
            this.renderEffectPixelShader = null;
            this.renderEffectVertexShaderDefinition = null;
            this.renderEffectPixelShaderDefinition = null;
            this.renderEffectVertexConstantOffsets = [];
            this.renderEffectPixelConstantOffsets = [];
        }

        private void EnsureScene()
        {
            this.multisampleDirty |= this.multisampleTarget != null;
            if (this.sceneBegun)
            {
                return;
            }

            this.device.BeginScene();
            this.sceneBegun = true;
        }

        private void EndSceneIfNeeded()
        {
            if (!this.sceneBegun)
            {
                return;
            }

            this.device.EndScene();
            this.sceneBegun = false;
        }

        private void BindCurrentRenderTarget()
        {
            // Detach extras before slot zero changes dimensions or returns to the swap chain.
            for (int slot = 1; slot < boundColorTargets; slot++) this.device.SetRenderTarget(slot, null);
            boundColorTargets = 1;
            EndMeshState();
            UnbindDepth();
            if (this.currentContext.IsScreen)
            {
                using Surface backBuffer = this.presentationSwapChain.GetBackBuffer(0);
                this.device.SetRenderTarget(0, backBuffer);
                this.device.Viewport = CreateViewport(Math.Max(1, BackBufferWidth), Math.Max(1, BackBufferHeight));
                return;
            }

            D3D9Texture texture = GetTexture(this.currentContext.Image);
            if (!texture.IsRenderTarget)
            {
                throw new ArgumentException("Current D3D9 render context is not a render target.");
            }

            using Surface singleSample = texture.MultisampleColor == null ? texture.Texture.GetSurfaceLevel(0) : null;
            this.device.SetRenderTarget(0, texture.MultisampleColor ?? singleSample);
            for (int slot = 1; slot < currentContext.TargetCount; slot++)
            {
                var attachment = GetTexture(currentContext.GetTarget(slot));
                if (!attachment.IsRenderTarget || attachment.Owner != this || attachment.IsDisposed)
                    throw new ArgumentException("Expected a live render attachment from this device.");
                using Surface extra = attachment.Texture.GetSurfaceLevel(0);
                this.device.SetRenderTarget(slot, extra);
                boundColorTargets++;
            }
            this.device.Viewport = CreateViewport(texture.Width, texture.Height);
        }

        private static RawViewport CreateViewport(int width, int height)
        {
            return new RawViewport
            {
                X = 0,
                Y = 0,
                Width = width,
                Height = height,
                MinDepth = 0f,
                MaxDepth = 1f
            };
        }

        private void SetScissorState(bool enabled, Rect rect)
        {
            this.currentScissorEnabled = enabled;
            this.currentScissorRect = enabled ? rect : default;
            ApplyScissor(enabled, rect);
        }

        private void ApplyScissor(bool enabled, Rect rect)
        {
            bool effectiveEnabled = enabled && rect.Width > 0 && rect.Height > 0;
            Rect effectiveRect = effectiveEnabled ? rect : default;
            if (this.appliedScissorStateValid && this.appliedScissorEnabled == effectiveEnabled && (!effectiveEnabled || this.appliedScissorRect == effectiveRect))
            {
                return;
            }

            if (!this.appliedScissorStateValid || this.appliedScissorEnabled != effectiveEnabled)
            {
                this.device.SetRenderState(RenderState.ScissorTestEnable, effectiveEnabled);
            }

            if (effectiveEnabled && (!this.appliedScissorStateValid || !this.appliedScissorEnabled || this.appliedScissorRect != effectiveRect))
            {
                this.device.ScissorRect = new RawRectangle(effectiveRect.X, effectiveRect.Y, Math.Max(effectiveRect.X, effectiveRect.X + effectiveRect.Width), Math.Max(effectiveRect.Y, effectiveRect.Y + effectiveRect.Height));
            }

            this.appliedScissorStateValid = true;
            this.appliedScissorEnabled = effectiveEnabled;
            this.appliedScissorRect = effectiveRect;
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
            if (!this.currentContext.IsScreen)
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

        private void AddTexturedVertex(float x, float y, float u, float v, VertexColor color, Transform2D? localTransform = null, Vector2 center = default)
        {
            AddVertex(x, y, u, v, color, true, localTransform, center);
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

            if (IsScreenTarget && Context?.ScreenScales != null)
            {
                ScreenScales scales = Context.ScreenScales;
                x = x * scales.ScaleRatioX + scales.TranslationX;
                y = y * scales.ScaleRatioY + scales.TranslationY;
            }

            // DX9 的像素中心在整数坐标上，补偿量以目标像素为单位。
            if (halfPixelOffset)
            {
                x -= 0.5f;
                y -= 0.5f;
            }

            this.vertices[this.vertexCount++] = new D3D9Vertex(x, y, u, v, ToPackedD3DColor(color));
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

            EnsureScene();
            EndMeshState();
            ApplyScissor(this.currentScissorEnabled, this.currentScissorRect);
            PrimitiveType primitiveType = this.currentPrimitiveType == D3D9PrimitiveType.Lines ? PrimitiveType.LineList : PrimitiveType.TriangleList;
            bool lines = this.currentPrimitiveType == D3D9PrimitiveType.Lines;
            int primitiveCount = lines ? this.vertexCount / 2 : this.indexCount / 3;
            if (primitiveCount > 0)
            {
                ApplyBlendMode(this.currentDrawMode);
                bool renderEffectActive = this.activeRenderEffectPass != null && this.currentContext == this.activeRenderEffectContext && CanDrawRenderEffect();
                if (renderEffectActive)
                {
                    DrawRenderEffectBatch(primitiveType, lines);
                }
                else
                {
                    ApplyBatchDeviceState();
                    int startVertex = UploadDynamicVertices(this.dynamicVertexBuffer, ref this.dynamicVertexOffset, DynamicVertexCapacity, this.vertices.AsSpan(0, this.vertexCount));
                    this.device.SetStreamSource(0, this.dynamicVertexBuffer, 0, sizeof(D3D9Vertex));
                    if (lines)
                    {
                        this.device.DrawPrimitives(primitiveType, startVertex, primitiveCount);
                    }
                    else
                    {
                        int startIndex = UploadDynamicIndices(this.dynamicIndexBuffer, ref this.dynamicIndexOffset, DynamicIndexCapacity, this.indices.AsSpan(0, this.indexCount));
                        this.device.SetIndices(this.dynamicIndexBuffer);
                        this.device.DrawIndexedPrimitives(primitiveType, startVertex, 0, this.vertexCount, startIndex, primitiveCount);
                    }
                }
            }

            this.vertexCount = 0;
            this.indexCount = 0;
        }

        private void DrawRenderEffectBatch(PrimitiveType primitiveType, bool lines)
        {
            D3D9Texture texture = this.currentTexture ?? this.whitePixel.Texture;
            this.device.SetTexture(0, texture.Texture);
            this.device.SetTexture(1, texture.Texture);
            foreach (var (name, slot, drawTexture) in effectSamplers)
            {
                var extra = effectTextures != null && effectTextures.TryGetValue(name, out var image) ? GetTexture(image) :
                    drawTexture ? texture : this.whitePixel.Texture;
                if (extra.IsDisposed || extra.Owner != this) throw new ArgumentException("Invalid effect texture.");
                for (int index = 0; index < currentContext.TargetCount; index++)
                    if (currentContext.GetTarget(index) is Image target && ReferenceEquals(GetTexture(target), extra))
                        throw new InvalidOperationException("Cannot sample an active render attachment.");
                this.device.SetTexture(slot, extra.Texture);
                this.device.SetSamplerState(slot, SamplerState.AddressU, TextureAddress.Clamp);
                this.device.SetSamplerState(slot, SamplerState.AddressV, TextureAddress.Clamp);
                this.device.SetSamplerState(slot, SamplerState.MinFilter, TextureFilter.Linear);
                this.device.SetSamplerState(slot, SamplerState.MagFilter, TextureFilter.Linear);
            }
            this.device.VertexDeclaration = this.effectVertexDeclaration;
            this.device.VertexShader = this.renderEffectVertexShader;
            this.device.PixelShader = this.renderEffectPixelShader;
            SetRenderEffectConstants(this.activeRenderEffectParameters);
            int effectVertexCount = lines ? this.vertexCount : this.indexCount;
            float viewportWidth = Math.Max(1, GetCurrentTargetWidth());
            float viewportHeight = Math.Max(1, GetCurrentTargetHeight());
            for (int i = 0; i < effectVertexCount; i++)
            {
                D3D9Vertex source = this.vertices[lines ? i : this.indices[i]];
                this.poolVertices[i] = new D3D9PoolVertex(source.X * 2.0f / viewportWidth - 1.0f, 1.0f - source.Y * 2.0f / viewportHeight, source.U, source.V, source.Color);
            }

            int startVertex = UploadDynamicVertices(this.dynamicPoolVertexBuffer, ref this.dynamicPoolVertexOffset, DynamicPoolVertexCapacity, this.poolVertices.AsSpan(0, effectVertexCount));
            this.device.SetStreamSource(0, this.dynamicPoolVertexBuffer, 0, sizeof(D3D9PoolVertex));
            this.device.DrawPrimitives(primitiveType, startVertex, lines ? effectVertexCount / 2 : effectVertexCount / 3);
            foreach (var sampler in effectSamplers)
                if (sampler.Slot > 0) this.device.SetTexture(sampler.Slot, null);
            InvalidateBatchDeviceState();
        }

        private void SetRenderEffectConstants(in RenderEffectParameterSnapshot parameters)
        {
            SetRenderEffectConstants(parameters, this.renderEffectVertexConstantOffsets, true);
            SetRenderEffectConstants(parameters, this.renderEffectPixelConstantOffsets, false);
        }

        private static int[] BuildRenderEffectConstantOffsets(WindFxShader shader)
        {
            List<int> offsets = [];
            // WindFX 快照采用 cbuffer 紧凑布局；SM2/3 的每个成员独占 float4 寄存器。
            // 保持 cbuffer 成员顺序，避免把向量拆成多个标量（旧实现仅适用于泳池）。
            foreach (WindFxShaderParameter parameter in shader.Parameters.OrderBy(parameter => parameter.Offset))
            {
                int componentCount = parameter.Type switch
                {
                    WindFxParameterType.Float or WindFxParameterType.Int => 1,
                    WindFxParameterType.Vector2 => 2,
                    WindFxParameterType.Vector3 => 3,
                    WindFxParameterType.Vector4 => 4,
                    WindFxParameterType.Matrix4x4 => 16,
                    _ => 0
                };
                if (componentCount == 0 || parameter.Offset < 0)
                {
                    continue;
                }

                int sourceOffset = parameter.Offset / sizeof(float);
                int registerComponents = (componentCount + 3) & ~3;
                for (int component = 0; component < registerComponents; component++)
                {
                    offsets.Add(component < componentCount && sourceOffset + component < RenderEffectParameterSnapshot.Capacity ? sourceOffset + component : -1);
                }
            }

            return offsets.ToArray();
        }

        private void SetRenderEffectConstants(in RenderEffectParameterSnapshot parameters, int[] offsets, bool vertexShader)
        {
            if (offsets.Length == 0)
            {
                return;
            }

            Span<RawVector4> constants = stackalloc RawVector4[offsets.Length / 4];
            Span<float> components = MemoryMarshal.Cast<RawVector4, float>(constants);
            for (int i = 0; i < offsets.Length; i++)
            {
                components[i] = offsets[i] >= 0 ? parameters[offsets[i]] : 0f;
            }

            if (vertexShader)
            {
                SetShaderConstants(constants, true);
            }
            else
            {
                SetShaderConstants(constants, false);
            }
        }

        private void SetShaderConstants(ReadOnlySpan<RawVector4> values, bool vertexShader)
        {
            // D3D9 常量寄存器属于设备阶段，多个 shader 共用同一份缓存。
            RenderConstantCache cache = vertexShader ? this.vertexConstantCache : this.pixelConstantCache;
            if (!cache.UpdateBytes(MemoryMarshal.AsBytes(values)))
            {
                return;
            }

            if (vertexShader)
            {
                this.device.SetVertexShaderConstant(0, values);
            }
            else
            {
                this.device.SetPixelShaderConstant(0, values);
            }
        }

        private static int UploadDynamicVertices<T>(VertexBuffer vertexBuffer, ref int vertexOffset, int vertexCapacity, ReadOnlySpan<T> data)
            where T : unmanaged
        {
            if (vertexOffset + data.Length > vertexCapacity)
            {
                vertexOffset = 0;
            }

            int startVertex = vertexOffset;
            LockFlags lockFlags = startVertex == 0 ? LockFlags.Discard : LockFlags.NoOverwrite;
            vertexBuffer.SetData(startVertex * sizeof(T), data, lockFlags);
            vertexOffset += data.Length;
            return startVertex;
        }

        private static int UploadDynamicIndices(IndexBuffer indexBuffer, ref int indexOffset, int indexCapacity, ReadOnlySpan<ushort> data)
        {
            if (indexOffset + data.Length > indexCapacity)
            {
                indexOffset = 0;
            }

            int startIndex = indexOffset;
            LockFlags lockFlags = startIndex == 0 ? LockFlags.Discard : LockFlags.NoOverwrite;
            indexBuffer.SetData(startIndex * sizeof(ushort), data, lockFlags);
            indexOffset += data.Length;
            return startIndex;
        }

        private void ApplyBatchDeviceState()
        {
            bool textured = this.currentTexture != null;
            if (!this.batchDeviceStateValid)
            {
                ApplyFixedFunctionVertexState();
                this.device.SetTexture(0, textured ? this.currentTexture.Texture : null);
                if (textured)
                {
                    ApplyTexturedStageState();
                }
                else
                {
                    ApplyUntexturedStageState();
                }
            }
            else
            {
                if (!ReferenceEquals(this.appliedTexture, this.currentTexture))
                {
                    this.device.SetTexture(0, textured ? this.currentTexture.Texture : null);
                }

                if (this.appliedTextured != textured)
                {
                    if (textured)
                    {
                        ApplyTexturedStageState();
                    }
                    else
                    {
                        ApplyUntexturedStageState();
                    }
                }
            }

            this.batchDeviceStateValid = true;
            this.appliedTexture = this.currentTexture;
            this.appliedTextured = textured;
        }

        private void InvalidateBatchDeviceState()
        {
            this.batchDeviceStateValid = false;
            this.appliedTexture = null;
        }

        private void ApplyFixedFunctionVertexState()
        {
            this.device.VertexShader = null;
            this.device.VertexFormat = d3D9VertexFormat;
        }

        private void ApplyTexturedStageState()
        {
            this.device.SetTexture(1, null);
            ApplyNormalTexturedStageState();
        }

        private void ApplyBlendMode(int drawMode)
        {
            bool sourceAlphaDestinationAlpha = drawMode == (int)DrawMode.SourceAlphaDestinationAlpha;
            this.device.SetRenderState(RenderState.SourceBlendAlpha, sourceAlphaDestinationAlpha ? Blend.SourceAlpha : Blend.One);
            this.device.SetRenderState(RenderState.DestinationBlendAlpha, sourceAlphaDestinationAlpha ? Blend.DestinationAlpha : Blend.InverseSourceAlpha);
            switch ((DrawMode)drawMode)
            {
                case DrawMode.Multiply:
                    this.device.SetRenderState(RenderState.SourceBlend, Blend.DestinationColor);
                    this.device.SetRenderState(RenderState.DestinationBlend, Blend.InverseSourceAlpha);
                    break;
                case DrawMode.SourceAlphaDestinationAlpha:
                    this.device.SetRenderState(RenderState.SourceBlend, Blend.One);
                    this.device.SetRenderState(RenderState.DestinationBlend, Blend.DestinationAlpha);
                    break;
                case DrawMode.Screen:
                    this.device.SetRenderState(RenderState.SourceBlend, Blend.One);
                    this.device.SetRenderState(RenderState.DestinationBlend, Blend.InverseSourceColor);
                    break;
                default:
                    this.device.SetRenderState(RenderState.SourceBlend, Blend.One);
                    this.device.SetRenderState(RenderState.DestinationBlend, Blend.InverseSourceAlpha);
                    break;
            }
        }

        private void ApplyUntexturedStageState()
        {
            this.device.PixelShader = null;
            this.device.SetTexture(1, null);
            this.device.SetTextureStageState(0, TextureStage.ColorOperation, TextureOperation.SelectArg2);
            this.device.SetTextureStageState(0, TextureStage.ColorArg2, TextureArgument.Diffuse);
            this.device.SetTextureStageState(0, TextureStage.AlphaOperation, TextureOperation.SelectArg2);
            this.device.SetTextureStageState(0, TextureStage.AlphaArg2, TextureArgument.Diffuse);
            DisableTextureStage(1);
        }

        private void ApplyNormalTexturedStageState()
        {
            this.device.PixelShader = null;
            this.device.SetTextureStageState(0, TextureStage.ColorOperation, TextureOperation.Modulate);
            this.device.SetTextureStageState(0, TextureStage.ColorArg1, TextureArgument.Texture);
            this.device.SetTextureStageState(0, TextureStage.ColorArg2, TextureArgument.Diffuse);
            this.device.SetTextureStageState(0, TextureStage.AlphaOperation, TextureOperation.Modulate);
            this.device.SetTextureStageState(0, TextureStage.AlphaArg1, TextureArgument.Texture);
            this.device.SetTextureStageState(0, TextureStage.AlphaArg2, TextureArgument.Diffuse);
            DisableTextureStage(1);
        }

        private void ApplyPixelShaderTexturedStageState(PixelShader pixelShader)
        {
            if (pixelShader == null)
            {
                ApplyNormalTexturedStageState();
                return;
            }

            this.device.PixelShader = pixelShader;
            this.device.SetTextureStageState(0, TextureStage.ColorOperation, TextureOperation.Modulate);
            this.device.SetTextureStageState(0, TextureStage.ColorArg1, TextureArgument.Texture);
            this.device.SetTextureStageState(0, TextureStage.ColorArg2, TextureArgument.Diffuse);
            this.device.SetTextureStageState(0, TextureStage.AlphaOperation, TextureOperation.Modulate);
            this.device.SetTextureStageState(0, TextureStage.AlphaArg1, TextureArgument.Texture);
            this.device.SetTextureStageState(0, TextureStage.AlphaArg2, TextureArgument.Diffuse);
            DisableTextureStage(1);
        }

        private void DisableTextureStage(int stage)
        {
            this.device.SetTextureStageState(stage, TextureStage.ColorOperation, TextureOperation.Disable);
            this.device.SetTextureStageState(stage, TextureStage.AlphaOperation, TextureOperation.Disable);
        }

        private byte[] ReadTextureBgra(D3D9Texture texture)
        {
            if (texture == null || texture.IsDisposed)
            {
                return Array.Empty<byte>();
            }

            if (!this.host.IsRenderThread)
            {
                return InvokeOnD3D9Thread(() => ReadTextureBgra(texture));
            }

            Flush();
            if (ReferenceEquals(this.multisampleTarget, texture)) ResolveMultisampleTarget();
            if (!texture.IsRenderTarget)
            {
                return ReadLockableTextureBgra(texture);
            }

            using Surface source = texture.Texture.GetSurfaceLevel(0);
            using Surface destination = Surface.CreateOffscreenPlain(this.device, texture.Width, texture.Height, Format.A8R8G8B8, Pool.SystemMemory);
            this.device.GetRenderTargetData(source, destination);
            return ReadSurfaceBgra(destination, texture.Width, texture.Height);
        }

        private static byte[] ReadLockableTextureBgra(D3D9Texture texture)
        {
            DataRectangle locked = texture.Texture.LockRectangle(0, LockFlags.ReadOnly);
            try
            {
                return CopyLockedBgra(locked, texture.Width, texture.Height, texture.Format);
            }
            finally
            {
                texture.Texture.UnlockRectangle(0);
            }
        }

        private static byte[] ReadSurfaceBgra(Surface surface, int width, int height)
        {
            DataRectangle locked = surface.LockRectangle(LockFlags.ReadOnly);
            try
            {
                return CopyLockedBgra(locked, width, height, Format.A8R8G8B8);
            }
            finally
            {
                surface.UnlockRectangle();
            }
        }

        private static void CopyBgra8888ToLockedTexture(byte* source, DataRectangle locked, int width, int height)
        {
            byte* destination = (byte*)locked.DataPointer;
            for (int row = 0; row < height; row++)
            {
                System.Buffer.MemoryCopy(source + row * width * 4, destination + row * locked.Pitch, locked.Pitch, width * 4);
            }
        }

        private static void CopyRgba8888ToLockedArgb8888Texture(byte* source, DataRectangle locked, int width, int height)
        {
            byte* destination = (byte*)locked.DataPointer;
            for (int row = 0; row < height; row++)
            {
                byte* sourceRow = source + row * width * 4;
                byte* destinationRow = destination + row * locked.Pitch;
                for (int x = 0; x < width; x++)
                {
                    int offset = x * 4;
                    destinationRow[offset] = sourceRow[offset + 2];
                    destinationRow[offset + 1] = sourceRow[offset + 1];
                    destinationRow[offset + 2] = sourceRow[offset];
                    destinationRow[offset + 3] = sourceRow[offset + 3];
                }
            }
        }

        private static void CopyRawToLockedTexture(byte* source, DataRectangle locked, int width, int height, int bytesPerPixel)
        {
            CopyRawRowsToLockedTexture(source, locked, checked(width * bytesPerPixel), height);
        }

        private static void CopyRawRowsToLockedTexture(byte* source, DataRectangle locked, int sourceRowByteCount, int rows)
        {
            byte* destination = (byte*)locked.DataPointer;
            for (int row = 0; row < rows; row++)
            {
                System.Buffer.MemoryCopy(source + row * sourceRowByteCount, destination + row * locked.Pitch, locked.Pitch, sourceRowByteCount);
            }
        }

        private static void CopyBgra8888ToLockedArgb4444Texture(byte* source, DataRectangle locked, int width, int height)
        {
            byte* destination = (byte*)locked.DataPointer;
            for (int row = 0; row < height; row++)
            {
                byte* sourceRow = source + row * width * 4;
                ushort* destinationRow = (ushort*)(destination + row * locked.Pitch);
                for (int x = 0; x < width; x++)
                {
                    int sourceOffset = x * 4;
                    byte blue = sourceRow[sourceOffset];
                    byte green = sourceRow[sourceOffset + 1];
                    byte red = sourceRow[sourceOffset + 2];
                    byte alpha = sourceRow[sourceOffset + 3];
                    destinationRow[x] = (ushort)(((alpha & 0xF0) << 8) | ((red & 0xF0) << 4) | (green & 0xF0) | (blue >> 4));
                }
            }
        }

        private static void CopyRgba5551ToLockedA1R5G5B5Texture(byte* source, DataRectangle locked, int width, int height)
        {
            byte* destination = (byte*)locked.DataPointer;
            for (int row = 0; row < height; row++)
            {
                ushort* sourceRow = (ushort*)(source + row * width * 2);
                ushort* destinationRow = (ushort*)(destination + row * locked.Pitch);
                for (int x = 0; x < width; x++)
                {
                    ushort value = sourceRow[x];
                    uint red = (uint)((value >> 11) & 0x1F);
                    uint green = (uint)((value >> 6) & 0x1F);
                    uint blue = (uint)((value >> 1) & 0x1F);
                    uint alpha = (uint)(value & 1);
                    destinationRow[x] = (ushort)((alpha << 15) | (red << 10) | (green << 5) | blue);
                }
            }
        }

        private static byte[] CopyLockedBgra(DataRectangle locked, int width, int height, Format format)
        {
            byte[] bgra = new byte[checked(width * height * 4)];
            fixed (byte* destination = bgra)
            {
                switch (format)
                {
                    case Format.Dxt1:
                    case Format.Dxt3:
                    case Format.Dxt5:
                    case Format.R5G6B5:
                        string encoding = format switch { Format.Dxt1 => "bc1", Format.Dxt3 => "bc2", Format.Dxt5 => "bc3", _ => "rgb565" };
                        int pitch = Assets.AssetTextureCodec.Pitch(encoding, width);
                        int rows = format == Format.R5G6B5 ? height : (height + 3) / 4;
                        byte[] packed = new byte[checked(rows * pitch)];
                        for (int row = 0; row < rows; row++)
                            new ReadOnlySpan<byte>((byte*)locked.DataPointer + row * locked.Pitch, pitch).CopyTo(packed.AsSpan(row * pitch));
                        Assets.AssetTextureCodec.Decode(encoding, false, packed, new(width, height, 0, packed.Length, pitch), 0, bgra);
                        Assets.AssetTextureUpload.SwapRedBlue(bgra);
                        break;
                    case Format.A8B8G8R8:
                        CopyLockedBgra8888(locked, width, height, destination);
                        Assets.AssetTextureUpload.SwapRedBlue(bgra);
                        break;
                    case Format.A8R8G8B8:
                        CopyLockedBgra8888(locked, width, height, destination);
                        break;
                    case Format.A1R5G5B5:
                        for (int y = 0; y < height; y++)
                        {
                            ushort* row = (ushort*)((byte*)locked.DataPointer + y * locked.Pitch);
                            for (int x = 0; x < width; x++)
                            {
                                int w = row[x], at = (y * width + x) * 4;
                                bgra[at] = Assets.AssetTextureUpload.ExpandFive(w);
                                bgra[at+1] = Assets.AssetTextureUpload.ExpandFive(w >> 5);
                                bgra[at+2] = Assets.AssetTextureUpload.ExpandFive(w >> 10);
                                bgra[at+3] = (byte)((w >> 15) * 255);
                            }
                        }
                        break;
                    case Format.A4R4G4B4:
                        CopyLockedArgb4444ToBgra(locked, width, height, destination);
                        break;
                    default:
                        throw new NotSupportedException($"Unsupported D3D9 texture format: {format}.");
                }
            }

            return bgra;
        }

        private static void CopyLockedBgra8888(DataRectangle locked, int width, int height, byte* destination)
        {
            byte* source = (byte*)locked.DataPointer;
            for (int row = 0; row < height; row++)
            {
                System.Buffer.MemoryCopy(source + row * locked.Pitch, destination + row * width * 4, width * 4, width * 4);
            }
        }

        private static void CopyLockedArgb4444ToBgra(DataRectangle locked, int width, int height, byte* destination)
        {
            byte* source = (byte*)locked.DataPointer;
            for (int row = 0; row < height; row++)
            {
                ushort* sourceRow = (ushort*)(source + row * locked.Pitch);
                byte* destinationRow = destination + row * width * 4;
                for (int x = 0; x < width; x++)
                {
                    ushort value = sourceRow[x];
                    int destinationOffset = x * 4;
                    destinationRow[destinationOffset] = Expand4To8(value & 0xF);
                    destinationRow[destinationOffset + 1] = Expand4To8((value >> 4) & 0xF);
                    destinationRow[destinationOffset + 2] = Expand4To8((value >> 8) & 0xF);
                    destinationRow[destinationOffset + 3] = Expand4To8((value >> 12) & 0xF);
                }
            }
        }

        private static byte Expand4To8(int value)
        {
            return (byte)((value << 4) | value);
        }

        private static RawColorBGRA ToRawColor(Color color)
        {
            return new RawColorBGRA((byte)color.Blue, (byte)color.Green, (byte)color.Red, (byte)color.Alpha);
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

        private static int ToPackedD3DColor(VertexColor color)
        {
            int a = ToByte(color.A);
            int r = ToByte(color.R);
            int g = ToByte(color.G);
            int b = ToByte(color.B);
            return unchecked((int)((uint)(a << 24) | (uint)(r << 16) | (uint)(g << 8) | (uint)b));
        }

        private static float ToFloat(int value)
        {
            return Math.Clamp(value, 0, 255) / 255f;
        }

        private static int ToByte(float value)
        {
            return Math.Clamp((int)MathF.Round(value * 255f), 0, 255);
        }

        private static byte[] ConvertPackedAbgrToBgra(ReadOnlySpan<int> data, int width, int height)
        {
            int pixelCount = checked(width * height);
            byte[] bgra = new byte[checked(pixelCount * 4)];
            int count = Math.Min(pixelCount, data.Length);
            for (int i = 0, dst = 0; i < count; i++, dst += 4)
            {
                uint value = unchecked((uint)data[i]);
                bgra[dst] = (byte)((value >> 16) & 0xFF);
                bgra[dst + 1] = (byte)((value >> 8) & 0xFF);
                bgra[dst + 2] = (byte)(value & 0xFF);
                bgra[dst + 3] = (byte)(value >> 24);
            }

            return bgra;
        }

        private static byte[] ConvertPackedArgbToBgra(ReadOnlySpan<int> data, int width, int height)
        {
            int pixelCount = checked(width * height);
            byte[] bgra = new byte[checked(pixelCount * 4)];
            int count = Math.Min(pixelCount, data.Length);
            for (int i = 0, dst = 0; i < count; i++, dst += 4)
            {
                uint value = unchecked((uint)data[i]);
                bgra[dst] = (byte)(value & 0xFF);
                bgra[dst + 1] = (byte)((value >> 8) & 0xFF);
                bgra[dst + 2] = (byte)((value >> 16) & 0xFF);
                bgra[dst + 3] = (byte)(value >> 24);
            }

            return bgra;
        }

        private static int[] ConvertBgraToPackedArgb(ReadOnlySpan<byte> bgra, int width, int height)
        {
            int pixelCount = checked(width * height);
            int[] data = new int[pixelCount];
            int count = Math.Min(pixelCount, bgra.Length / 4);
            for (int i = 0, src = 0; i < count; i++, src += 4)
            {
                data[i] = (bgra[src + 3] << 24) | (bgra[src + 2] << 16) | (bgra[src + 1] << 8) | bgra[src];
            }

            return data;
        }

        private static byte[] ConvertRgbaToBgra(ReadOnlySpan<byte> rgba)
        {
            byte[] bgra = new byte[rgba.Length];
            int count = rgba.Length / 4;
            for (int i = 0, src = 0; i < count; i++, src += 4)
            {
                bgra[src] = rgba[src + 2];
                bgra[src + 1] = rgba[src + 1];
                bgra[src + 2] = rgba[src];
                bgra[src + 3] = rgba[src + 3];
            }

            return bgra;
        }

        private static byte[] ConvertRgbaToBgra(ReadOnlySpan<byte> rgba, int width, int height)
        {
            int byteCount = checked(width * height * 4);
            return ConvertRgbaToBgra(rgba[..Math.Min(byteCount, rgba.Length)]);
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
            this.whitePixel?.Dispose();
            DisposeMeshResources();
            DisposeShaderResources();
            EndSceneIfNeeded();
            if (this.device != null)
            {
                this.device.SetStreamSource(0, null, 0, 0);
                this.device.SetIndices(null);
                using Surface implicitBackBuffer = this.device.GetBackBuffer(0, 0);
                this.device.SetRenderTarget(0, implicitBackBuffer);
            }

            foreach (var target in this.resettableTextures)
            {
                target.MultisampleColor?.Dispose();
                target.ReleaseDeviceTexture()?.Dispose();
            }
            this.resettableTextures.Clear();
            DisposeDynamicVertexBuffers();
            this.presentationSwapChain?.Dispose();
            this.device?.Dispose();
            this.direct3D?.Dispose();
            this.device = null;
            this.presentationSwapChain = null;
            this.direct3D = null;
        }

        [StructLayout(LayoutKind.Sequential)]
        private readonly struct D3D9Vertex
        {
            public readonly float X;
            public readonly float Y;
            public readonly float Z;
            public readonly float Rhw;
            public readonly int Color;
            public readonly float U;
            public readonly float V;
            public D3D9Vertex(float x, float y, float u, float v, int color)
            {
                this.X = x;
                this.Y = y;
                this.Z = 0f;
                this.Rhw = 1f;
                this.Color = color;
                this.U = u;
                this.V = v;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private readonly struct D3D9PoolVertex
        {
            public readonly float X;
            public readonly float Y;
            public readonly float U;
            public readonly float V;
            public readonly int Color;
            public D3D9PoolVertex(float x, float y, float u, float v, int color)
            {
                this.X = x;
                this.Y = y;
                this.U = u;
                this.V = v;
                this.Color = color;
            }
        }

        private readonly record struct VertexColor(float R, float G, float B, float A);
        private readonly record struct ResettableTextureState(D3D9Texture Texture, byte[] Bgra);

        internal sealed class D3D9Texture : IDisposable
        {
            private readonly D3D9GraphicsDriver driver;
            private bool disposed;
            public D3D9Texture(D3D9GraphicsDriver driver, Texture texture, int width, int height, bool isRenderTarget, Format format, Pool pool)
            {
                this.driver = driver;
                Texture = texture;
                Width = width;
                Height = height;
                IsRenderTarget = isRenderTarget;
                Format = format;
                Pool = pool;
            }

            public Texture Texture { get; private set; }
            public Surface MultisampleColor;
            public Surface DepthSurface;
            public D3D9GraphicsDriver Owner => this.driver;
            public int Width { get; }
            public int Height { get; }
            public bool IsRenderTarget { get; }
            public Format Format { get; set; }
            public Pool Pool { get; }
            public bool IsDisposed => this.disposed || Texture == null || Texture.IsDisposed;
            public bool IsDeviceTextureDisposed => Texture == null || Texture.IsDisposed;

            public void Dispose()
            {
                if (this.disposed)
                {
                    return;
                }

                this.disposed = true;
                this.driver.DeleteTexture(this);
                Texture = null;
            }

            internal Texture ReleaseDeviceTexture()
            {
                Texture texture = Texture;
                Texture = null;
                return texture;
            }

            internal void ReplaceDeviceTexture(Texture texture)
            {
                if (this.disposed)
                {
                    texture?.Dispose();
                    return;
                }

                Texture = texture;
            }
        }

        internal sealed class D3D9DeviceImage : DeviceImage
        {
            private readonly D3D9GraphicsDriver driver;
            private readonly bool ownsTexture;
            public D3D9DeviceImage(D3D9GraphicsDriver driver, D3D9Texture texture, bool ownsTexture, int s, int t, int width, int height) : base(width, height)
            {
                this.driver = driver ?? throw new ArgumentNullException(nameof(driver));
                Texture = texture ?? throw new ArgumentNullException(nameof(texture));
                this.ownsTexture = ownsTexture;
                this.GraphicsDriver = driver;
                if (texture.MultisampleColor != null)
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

            public D3D9Texture Texture { get; private set; }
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

                byte[] bgra = this.driver.ReadTextureBgra(Texture);
                this.Bits = ConvertBgraToPackedArgb(bgra, Texture.Width, Texture.Height);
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

                byte[] bgra = ConvertPackedArgbToBgra(this.Bits, Texture.Width, Texture.Height);
                this.driver.UploadTextureBgra(Texture, 0, 0, Texture.Width, Texture.Height, bgra);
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
