using System;
using System.Buffers.Binary;

namespace WindEngine
{
    /// <summary>CPU framebuffer and textures. The host only presents the completed bitmap.</summary>
    public sealed class SoftwareGraphicsDriver : IGraphicsDriver, Assets.IAssetTextureDriver
    {
        public RenderContext Context => RenderDevice.Context;

        private readonly IGraphicsDriverHost host;
        private SoftwareImage screen;
        private bool disposed;
        internal Transform2D? FrameTransform;
        internal ulong TransformVersion;
        public SoftwareGraphicsDriver(IGraphicsDriverHost host, SoftwareEffectRegistry effects = null)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            Effects = effects ?? new SoftwareEffectRegistry();
            Effects.Register("SpineTwoColor", static (texel, color, constants) => new System.Numerics.Vector4((texel.W - texel.X) * constants[0] + texel.X * color.X, (texel.W - texel.Y) * constants[1] + texel.Y * color.Y, (texel.W - texel.Z) * constants[2] + texel.Z * color.Z, texel.W * color.W));
            RenderDevice = new SoftwareRenderDevice(this);
            OnDrawableSizeChanged();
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
        public int ViewportWidth => Target.TextureWidth;
        public int ViewportHeight => Target.TextureHeight;
        public bool SupportsRenderEffects => true;
        public SoftwareEffectRegistry Effects { get; }

        public static bool SupportsDrawMode(DrawMode mode) => SoftwareImage.SupportsDrawMode((int)mode);
        public ReadOnlySpan<int> Framebuffer => this.screen.Bits;
        public int FramebufferWidth => this.screen.TextureWidth;
        public int FramebufferHeight => this.screen.TextureHeight;

        /// <summary>Copies a completed frame to a platform bitmap, respecting its byte pitch.</summary>
        public void CopyFramebuffer(Span<byte> destination, int pitch, bool rgba = false)
        {
            int width = FramebufferWidth;
            int height = FramebufferHeight;
            ArgumentOutOfRangeException.ThrowIfLessThan(pitch, checked(width * 4));
            ArgumentOutOfRangeException.ThrowIfLessThan(destination.Length, checked((height - 1) * pitch + width * 4));
            for (int y = 0; y < height; y++)
            {
                Span<byte> row = destination.Slice(y * pitch, width * 4);
                for (int x = 0; x < width; x++)
                {
                    int pixel = this.screen.Bits[y * width + x];
                    BinaryPrimitives.WriteInt32LittleEndian(row.Slice(x * 4, 4), rgba ? SwapRedBlue(pixel) : pixel);
                }
            }
        }

        internal SoftwareImage Target => RenderDevice.GetCurrentContext().IsScreen ? this.screen : RequireImage(RenderDevice.GetCurrentContext().Image);

        public void OnDrawableSizeChanged()
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            int width = Math.Max(1, BackBufferWidth);
            int height = Math.Max(1, BackBufferHeight);
            if (this.screen?.TextureWidth == width && this.screen.TextureHeight == height)
            {
                return;
            }

            this.screen?.Dispose();
            this.screen = new SoftwareImage(this, width, height);
        }

        internal static SoftwareImage RequireImage(Image image)
        {
            return SoftwareImage.RequireImage(image);
        }

        public DeviceImage CreateImage(int width, int height)
        {
            ObjectDisposedException.ThrowIf(this.disposed, this);
            return new SoftwareImage(this, width, height);
        }

        public bool ConsumesUploadBeforeReturn => true;

        public bool SupportsAssetTexture(string encoding, IReadOnlyList<Assets.AssetMip> mips)
            => encoding == "bgra8888" && mips.Count == 1;

        public DeviceImage CreateAssetTexture(string encoding, IReadOnlyList<Assets.AssetMip> mips, ReadOnlyMemory<byte> data)
        {
            if (!SupportsAssetTexture(encoding, mips)) throw new NotSupportedException(encoding);
            var mip = mips[0];
            if (mip.RowPitch != checked(mip.Width * 4) || mip.Length != checked(mip.RowPitch * mip.Height))
                throw new InvalidDataException("Invalid software texture layout.");
            var pixels = data.Span.Slice(checked((int)mip.Offset), mip.Length);
            var image = (SoftwareImage)CreateImage(mip.Width, mip.Height);
            pixels.CopyTo(System.Runtime.InteropServices.MemoryMarshal.AsBytes(image.Bits.AsSpan()));
            return image;
        }

        public DeviceImage CreateRenderTarget(int width, int height) => CreateImage(width, height);
        public DeviceImage CreateImage(ReadOnlySpan<ushort> pixels, int width, int height, PixelFormat format)
        {
            uint ptxFormat = format switch
            {
                PixelFormat.kPixelFormat_RGBA4444 => (uint)RawTextureFormat.Rgba4444,
                PixelFormat.kPixelFormat_RGBA5551 => (uint)RawTextureFormat.Rgba5551,
                PixelFormat.kPixelFormat_RGB565 => (uint)RawTextureFormat.Rgb565,
                _ => throw new NotSupportedException($"Unsupported software pixel format: {format}.")
            };
            ArgumentOutOfRangeException.ThrowIfLessThan(pixels.Length, checked(width * height));
            SoftwareImage image = (SoftwareImage)CreateImage(width, height);
            for (int i = 0; i < image.Bits.Length; i++)
            {
                image.Bits[i] = Decode16(pixels[i], ptxFormat);
            }

            return image;
        }

        public Image CreateImage(Image parent, int s, int t, int width, int height)
        {
            RequireImage(parent);
            return new Image(parent, s, t, width, height);
        }

        public DeviceImage CreateImageFromNativeTexture(object nativeTexture, int s, int t, int width, int height)
        {
            if (nativeTexture is not SoftwareImage image || image.IsDisposed)
            {
                throw new NotSupportedException("GPU textures cannot be used by the software backend.");
            }

            return new SoftwareImage(this, image, s, t, width, height);
        }

        public DeviceImage CreateImageFromNativeRenderTarget(object nativeRenderTarget)
        {
            if (nativeRenderTarget is not SoftwareImage image)
            {
                throw new NotSupportedException("GPU render targets cannot be used by the software backend.");
            }

            return CreateImageFromNativeTexture(image, 0, 0, image.TextureWidth, image.TextureHeight);
        }

        public DeviceImage CreateImageCopy(Image image)
        {
            if (Assets.AssetImage.TryCopy(this, image, out var assetCopy)) return assetCopy;
            SoftwareImage source = RequireImage(image);
            SoftwareImage copy = (SoftwareImage)CreateImage(source.TextureWidth, source.TextureHeight);
            source.Bits.CopyTo(copy.Bits, 0);
            return copy;
        }

        // Public uploads/readbacks use packed ABGR, like the existing graphics drivers.
        // CPU rasterization and GDI use premultiplied ARGB (BGRA bytes on little-endian hosts).
        public void GetImageData(Image image, int[] data)
        {
            if (Assets.AssetImage.Read(this, image, data)) return;
            int[] pixels = RequireImage(image).Bits;
            for (int i = 0; i < Math.Min(data.Length, pixels.Length); i++)
            {
                data[i] = SwapRedBlue(pixels[i]);
            }
        }

        public void SetImageData(Image image, int[] data) => SetImageData(image, null, data);
        public void SetImageData(Image image, Rect? destination, Array data)
        {
            if (Assets.AssetImage.Write(this, image, destination, data)) return;
            SoftwareImage target = RequireImage(image);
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
                        _ => throw new NotSupportedException($"Unsupported software upload type: {data.GetType()}.")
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
            OnDrawableSizeChanged();
        }

        public void BeginFrame(int drawMode, RenderSortMode sortMode, RenderRasterizerMode rasterizerMode, Transform2D? transform)
        {
            this.FrameTransform = transform;
            this.TransformVersion = Context.TransformStackVersion;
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
            this.screen.Dispose();
        }
    }
}
