using System;
using System.Buffers.Binary;
using WindEngine.Textures;

namespace WindEngine
{
    /// <summary>Resource uploads and readbacks without a framebuffer or rasterization.</summary>
    public sealed class HeadlessGraphicsDriver : GraphicsImageAccess, IGraphicsDriver, IAssetTextureDriver
    {
        public RenderContext Context => RenderDevice.Context;

        private readonly IGraphicsDriverHost host;
        private bool disposed;
        public HeadlessGraphicsDriver(IGraphicsDriverHost host, RenderDevice device = null)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            RenderDevice = device ?? new NullRenderDevice();
        }

        public RenderDevice RenderDevice { get; }
        public object NativeSpriteBatch => null;
        public object NativeGraphicsDevice => null;
        public int BackBufferWidth => this.host.BackBufferWidth;
        public int BackBufferHeight => this.host.BackBufferHeight;
        public int DisplayWidth => this.host.DisplayWidth;
        public int DisplayHeight => this.host.DisplayHeight;
        public bool CanToggleFullScreen => this.host.CanToggleFullScreen;
        public bool IsFullScreen => this.host.IsFullScreen;
        public int PreferredBackBufferWidth { get; private set; } = 800;
        public int PreferredBackBufferHeight { get; private set; } = 600;
        public int ViewportWidth => RenderDevice.GetCurrentContext().Image?.Width ?? BackBufferWidth;
        public int ViewportHeight => RenderDevice.GetCurrentContext().Image?.Height ?? BackBufferHeight;
        public bool SupportsRenderEffects => RenderDevice.SupportsRenderEffects;

        private static HeadlessTexture RequireImage(Image image)
        {
            return HeadlessTexture.RequireImage(image);
        }

        public override DeviceImage CreateImage(int width, int height)
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            return new HeadlessTexture(this, width, height);
        }

        public bool ConsumesUploadBeforeReturn => true;

        public bool SupportsAssetTexture(string encoding, IReadOnlyList<AssetMip> mips)
            => encoding == "bgra8888" && mips.Count == 1;

        public DeviceImage CreateAssetTexture(string encoding, IReadOnlyList<AssetMip> mips, ReadOnlyMemory<byte> data)
        {
            if (!SupportsAssetTexture(encoding, mips)) throw new NotSupportedException(encoding);
            var mip = mips[0];
            if (mip.RowPitch != checked(mip.Width * 4) || mip.Length != checked(mip.RowPitch * mip.Height))
                throw new InvalidDataException("Invalid headless texture layout.");
            var pixels = data.Span.Slice(checked((int)mip.Offset), mip.Length);
            var image = (HeadlessTexture)CreateImage(mip.Width, mip.Height);
            pixels.CopyTo(System.Runtime.InteropServices.MemoryMarshal.AsBytes(image.Bits.AsSpan()));
            return image;
        }

        public DeviceImage CreateRenderTarget(int width, int height) =>
            new HeadlessTexture(this, width, height) { IsRenderTarget = true };
        public DeviceImage CreateImage(ReadOnlySpan<ushort> pixels, int width, int height, PixelFormat format)
        {
            uint ptxFormat = format switch
            {
                PixelFormat.kPixelFormat_RGBA4444 => (uint)RawTextureFormat.Rgba4444,
                PixelFormat.kPixelFormat_RGBA5551 => (uint)RawTextureFormat.Rgba5551,
                PixelFormat.kPixelFormat_RGB565 => (uint)RawTextureFormat.Rgb565,
                _ => throw new NotSupportedException($"Unsupported headless pixel format: {format}.")
            };
            ArgumentOutOfRangeException.ThrowIfLessThan(pixels.Length, checked(width * height));
            HeadlessTexture image = (HeadlessTexture)CreateImage(width, height);
            for (int i = 0; i < image.Bits.Length; i++)
            {
                image.Bits[i] = Decode16(pixels[i], ptxFormat);
            }

            return image;
        }

        public Image CreateImage(Image parent, int s, int t, int width, int height)
        {
            RequireImage(parent);
            return new ImageView(parent, s, t, width, height);
        }

        public DeviceImage CreateImageFromNativeTexture(object nativeTexture, int s, int t, int width, int height)
        {
            if (nativeTexture is not HeadlessTexture image || image.IsDisposed)
            {
                throw new NotSupportedException("GPU textures cannot be used by the headless backend.");
            }

            return new HeadlessTexture(this, image, s, t, width, height);
        }

        public DeviceImage CreateImageFromNativeRenderTarget(object nativeRenderTarget)
        {
            if (nativeRenderTarget is not HeadlessTexture image)
            {
                throw new NotSupportedException("GPU render targets cannot be used by the headless backend.");
            }

            return CreateImageFromNativeTexture(image, 0, 0, image.TextureWidth, image.TextureHeight);
        }

        protected override DeviceImage CopyDeviceImage(Image image)
        {
            HeadlessTexture source = RequireImage(image);
            HeadlessTexture copy = (HeadlessTexture)CreateImage(source.TextureWidth, source.TextureHeight);
            source.Bits.CopyTo(copy.Bits, 0);
            return copy;
        }

        // Public uploads/readbacks use packed ABGR, like the existing graphics drivers.
        // Headless textures store premultiplied ARGB (BGRA bytes on little-endian hosts).
        protected override void ReadDeviceImage(Image image, int[] data)
        {
            int[] pixels = RequireImage(image).Bits;
            for (int i = 0; i < Math.Min(data.Length, pixels.Length); i++)
            {
                data[i] = SwapRedBlue(pixels[i]);
            }
        }

        protected override void WriteDeviceImage(Image image, Rect? destination, Array data)
        {
            HeadlessTexture target = RequireImage(image);
            Rect rect = destination ?? new Rect(0, 0, target.TextureWidth, target.TextureHeight);
            if (rect.X < 0 || rect.Y < 0 || rect.Width < 0 || rect.Height < 0 || (long)rect.X + rect.Width > target.TextureWidth || (long)rect.Y + rect.Height > target.TextureHeight)
            {
                throw new ArgumentOutOfRangeException(nameof(destination));
            }

            int count = checked(rect.Width * rect.Height);
            int required = data is byte[]? checked(count * 4) : count;
            ArgumentOutOfRangeException.ThrowIfLessThan(data.Length, required);
            for (int y = 0, i = 0; y < rect.Height; y++)
            {
                for (int x = 0; x < rect.Width; x++, i++)
                {
                    int pixel = data switch
                    {
                        int[] packed => SwapRedBlue(packed[i]),
                        byte[] rgba => SwapRedBlue(BinaryPrimitives.ReadInt32LittleEndian(rgba.AsSpan(i * 4, 4))),
                        ushort[] rgb565 => Decode16(rgb565[i], (uint)RawTextureFormat.Rgb565),
                        _ => throw new NotSupportedException($"Unsupported headless upload type: {data.GetType()}.")
                    };
                    target.Bits[(rect.Y + y) * target.TextureWidth + rect.X + x] = pixel;
                }
            }
        }

        internal static int SwapRedBlue(int value)
        {
            uint pixel = (uint)value;
            return (int)((pixel & 0xFF00FF00) | ((pixel & 255) << 16) | ((pixel >> 16) & 255));
        }

        internal static int Decode16(ushort value, uint format)
        {
            if (format is (uint)RawTextureFormat.Rgba4444 or (uint)RawTextureFormat.Rgba4444Tile)
            {
                return ((value & 15) * 17 << 24) | ((value >> 12) * 17 << 16) | (((value >> 8) & 15) * 17 << 8) | (((value >> 4) & 15) * 17);
            }

            bool rgb565 = format is (uint)RawTextureFormat.Rgb565 or (uint)RawTextureFormat.Rgb565Tile;
            int r = value >> 11;
            int g = rgb565 ? (value >> 5) & 63 : (value >> 6) & 31;
            int b = rgb565 ? value & 31 : (value >> 1) & 31;
            int a = rgb565 || (value & 1) != 0 ? 255 : 0;
            return (a << 24) | (((r << 3) | (r >> 2)) << 16) | ((rgb565 ? (g << 2) | (g >> 4) : (g << 3) | (g >> 2)) << 8) | (b << 3) | (b >> 2);
        }

        public void SetPreferredBackBufferSize(int width, int height)
        {
            PreferredBackBufferWidth = Math.Max(1, width);
            PreferredBackBufferHeight = Math.Max(1, height);
        }

        public void SetFullScreen(bool isFullScreen) => this.host.SetFullScreen(isFullScreen);
        public void ToggleFullScreen() => this.host.ToggleFullScreen();
        public void SetHardwareModeSwitch(bool hardwareModeSwitch)
        {
        }

        public void SetSupportedOrientations(RenderDisplayOrientation supportedOrientations)
        {
        }

        public void ApplyScreenChanges()
        {
            this.host.SetPreferredWindowSize(PreferredBackBufferWidth, PreferredBackBufferHeight);
        }

        public void BeginFrame(int drawMode, RenderSortMode sortMode, RenderRasterizerMode rasterizerMode, Transform2D? transform)
        {
            if (RenderDevice is CommandRecorder recorder) recorder.FrameTransform = transform;
            Context.SpriteBatchBegan = true;
        }

        public void EndFrame() => Context.SpriteBatchBegan = false;
        public void SetupPrimitiveMatrices()
        {
        }

        public void SetupPrimitiveMatrices(int width, int height)
        {
        }

        public void EndDrawImageTransformed(Graphics graphics, bool startSpriteBatch)
        {
            Context.SpriteBatchBegan = startSpriteBatch && graphics != null;
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
        }
    }
}
