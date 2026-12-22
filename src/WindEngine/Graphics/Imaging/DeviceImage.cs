using WindEngine.Textures;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using System;

namespace WindEngine.Graphics.Imaging
{
    public sealed record DeviceImageLockInfo(Rect LockRect, int[] Bits, int Pitch);

    public abstract class DeviceImage : Image
    {
        private int[] staging;
        private bool disposed;
        protected DeviceImage(IGraphicsDriver driver, int width, int height, bool renderTarget = false, bool multisampled = false)
            : this(driver, width, height, renderTarget, multisampled, (long)width * height * 4) { }

        private protected DeviceImage(IGraphicsDriver driver, int width, int height, bool renderTarget, bool multisampled, long storageBytes)
            : base(width, height)
        {
            GraphicsDriver = driver ?? throw new ArgumentNullException(nameof(driver));
            this.renderTarget = renderTarget;
            if (multisampled) samples = RequestedSampleCount = IMultisampleRenderTargetDriver.SampleCount;
            memory = driver.RenderDevice?.Memory;
            SetStorageBytes(storageBytes);
        }

        public IGraphicsDriver GraphicsDriver { get; }
        private readonly GraphicsMemory memory;
        private bool renderTarget;
        private int samples = 1;
        private long baseBytes;
        internal AssetImage ReloadOwner { get; set; }
        internal long StorageBytes => baseBytes * (samples > 1 ? samples + 1 : 1);
        internal void SetStorageBytes(long size)
        {
            long old = StorageBytes;
            baseBytes = size;
            memory?.AccountImage(renderTarget, StorageBytes - old);
        }

        internal DeviceImage AccountMipChain(IEnumerable<AssetMip> levels)
        {
            long bytes = 0;
            foreach (var level in levels) bytes += level.Length;
            SetStorageBytes(bytes);
            return this;
        }

        public bool IsRenderTarget
        {
            get => renderTarget;
            internal set
            {
                if (renderTarget == value) return;
                memory?.AccountImage(renderTarget, -StorageBytes);
                renderTarget = value;
                memory?.AccountImage(renderTarget, StorageBytes);
            }
        }
        public int LockCount { get; private set; }
        public bool HasLock => LockCount > 0;
        internal int DrawingScopes { get; set; }
        public override bool IsDisposed => disposed;
        public DrawingContext GetGraphics(RenderContext context) => context.CreateGraphics(this);

        private protected override void PrepareSizeChange(int width, int height)
        {
            if (HasLock || (IsRenderTarget && (width != PixelWidth || height != PixelHeight)))
                throw new InvalidOperationException("Locked images and render targets cannot be rescaled.");
        }

        /// <summary>The sample count requested when this target was created.</summary>
        public int RequestedSampleCount { get; internal set; } = 1;
        /// <summary>The number of samples used for rendering. Sampling and readback use the resolved image.</summary>
        public int ActualSampleCount
        {
            get => samples;
            internal set
            {
                long old = StorageBytes;
                samples = value;
                memory?.AccountImage(renderTarget, StorageBytes - old);
            }
        }

        private Rect LogicalToNativeLockRect(Rect lockRect)
        {
            int x1 = (int)((long)lockRect.X * PixelWidth / Width);
            int y1 = (int)((long)lockRect.Y * PixelHeight / Height);
            int x2 = (int)((((long)lockRect.X + lockRect.Width) * PixelWidth + Width - 1L) / Width);
            int y2 = (int)((((long)lockRect.Y + lockRect.Height) * PixelHeight + Height - 1L) / Height);
            return new Rect(x1, y1, x2 - x1, y2 - y1);
        }

        public override ImageDataLocation DataLocation => IsDisposed ? ImageDataLocation.None :
            HasLock ? ImageDataLocation.CpuAndGpu : ImageDataLocation.Gpu;

        public DeviceImageLockInfo? Lock(Rect lockRect)
        {
            BclCompat.ThrowIfDisposed(IsDisposed, this);
            if (ActualSampleCount > 1)
                throw new NotSupportedException("Use GetImageData to read a multisampled scene target.");

            Rect imageRect = new(0, 0, this.Width, this.Height);
            bool full = lockRect.Width <= 0 || lockRect.Height <= 0;
            Rect clippedLogicalRect = full ? imageRect : lockRect.Intersection(imageRect);
            if (clippedLogicalRect.Width <= 0 || clippedLogicalRect.Height <= 0)
            {
                return null;
            }

            Rect clippedRect = full ? Region : LogicalToNativeLockRect(clippedLogicalRect).Intersection(Region);
            if (clippedRect.Width <= 0 || clippedRect.Height <= 0)
            {
                return null;
            }

            if (LockCount == 0)
            {
                var pixels = new int[checked(PixelWidth * PixelHeight)];
                GraphicsDriver.GetImageData(GetRenderSource(), pixels);
                PixelBuffer.SwapRedBlue(pixels);
                staging = pixels;
            }
            var info = new DeviceImageLockInfo(clippedRect, staging, checked(PixelWidth * 4));
            LockCount++;
            return info;
        }

        public void Unlock()
        {
            BclCompat.ThrowIfDisposed(IsDisposed, this);
            if (LockCount == 0) throw new InvalidOperationException("The image is not locked.");
            if (--LockCount > 0) return;
            var pixels = staging;
            staging = null;
            PixelBuffer.SwapRedBlue(pixels);
            GraphicsDriver.SetImageData(this, pixels);
        }

        public sealed override void Dispose()
        {
            if (disposed) return;
            disposed = true;
            ReloadOwner?.ForgetSource();
            SetStorageBytes(0);
            staging = null;
            LockCount = 0;
            ReleaseResource();
        }

        protected abstract void ReleaseResource();
    }

    internal interface ITextureStorage
    {
        long AllocationBytes { get; }
    }

    internal interface ITextureResource : IDisposable
    {
        int Width { get; }
        int Height { get; }
        bool IsRenderTarget { get; }
        bool IsDisposed { get; }
    }

    internal abstract class TextureImage<T>(IGraphicsDriver driver, T texture, bool ownsTexture, bool multisampled)
        : DeviceImage(driver, texture.Width, texture.Height, texture.IsRenderTarget, multisampled,
            texture is ITextureStorage storage ? storage.AllocationBytes : (long)texture.Width * texture.Height * 4)
        where T : class, ITextureResource
    {
        public T Texture { get; private set; } = texture;
        internal bool OwnsTexture { get; } = ownsTexture;
        public override bool IsDisposed => base.IsDisposed || Texture.IsDisposed;
        internal override object ResourceIdentity => Texture;

        protected override void ReleaseResource()
        {
            var resource = Texture;
            try { if (OwnsTexture) ReleaseTexture(resource); }
            finally { Texture = null; }
        }

        protected virtual void ReleaseTexture(T resource) => resource.Dispose();
    }
}
