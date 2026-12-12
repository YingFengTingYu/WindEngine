using System;

namespace WindEngine
{
    public class DeviceImageLockInfo
    {
        public Rect LockRect;
        public Array Bits;
        public int Pitch;
    }

    public abstract class DeviceImage : Image
    {
        public IGraphicsDriver GraphicsDriver { get; protected set; }
        public bool IsRenderTarget { get; protected internal set; }
        protected internal int ActualWidth;
        protected internal int ActualHeight;
        private int[] staging;
        public Graphics GetGraphics(RenderContext context) => context.CreateGraphics(this);
        public bool NativeDataExplicit;
        public bool NativeDataMissing;
        public int LockCount { get; private set; }
        public DeviceImageLockInfo LockInfo { get; private set; }
        public object NativeImageData;
        protected DeviceImage()
        {
            this.GraphicsDriver = null;
            this.NativeDataExplicit = false;
            this.NativeDataMissing = false;
            this.LockCount = 0;
            this.LockInfo = null;
            this.NativeImageData = null;
        }

        protected DeviceImage(int width, int height) : this()
        {
            Reset(width, height);
            this.ActualWidth = width;
            this.ActualHeight = height;
        }

        private int LockWidth => this.ActualWidth > 0 ? this.ActualWidth : this.Width;
        private int LockHeight => this.ActualHeight > 0 ? this.ActualHeight : this.Height;
        public bool HasNativeData => this.NativeImageData != null && !this.NativeDataMissing;
        public bool HasLock => this.LockCount > 0;
        /// <summary>The sample count requested when this target was created.</summary>
        public int RequestedSampleCount { get; internal set; } = 1;
        /// <summary>The number of samples used for rendering. Sampling and readback use the resolved image.</summary>
        public int ActualSampleCount { get; internal set; } = 1;

        private Rect LogicalToNativeLockRect(Rect lockRect)
        {
            double invScale = this.InvScale > 0f ? this.InvScale : 1.0;
            int x1 = this.S + (int)Math.Floor(lockRect.X * invScale);
            int y1 = this.T + (int)Math.Floor(lockRect.Y * invScale);
            int x2 = this.S + (int)Math.Ceiling((lockRect.X + lockRect.Width) * invScale);
            int y2 = this.T + (int)Math.Ceiling((lockRect.Y + lockRect.Height) * invScale);
            return new Rect(x1, y1, x2 - x1, y2 - y1);
        }

        public override ImageDataLocation DataLocation => (this.NativeImageData != null && !this.NativeDataMissing ? ImageDataLocation.Gpu : ImageDataLocation.None) | (staging != null ? ImageDataLocation.Cpu : ImageDataLocation.None);

        protected internal void SetNativeData(object nativeImageData, bool explicitNativeData)
        {
            this.NativeImageData = nativeImageData;
            this.NativeDataExplicit = explicitNativeData;
            this.NativeDataMissing = nativeImageData == null;

        }

        public virtual DeviceImageLockInfo Lock(Rect lockRect)
        {
            if (ActualSampleCount > 1)
                throw new NotSupportedException("Use GetImageData to read a multisampled scene target.");
            ObjectDisposedException.ThrowIf(IsDisposed, this);

            Rect imageRect = new(0, 0, this.Width, this.Height);
            if (lockRect.Width <= 0 || lockRect.Height <= 0)
            {
                lockRect = imageRect;
            }

            Rect clippedLogicalRect = lockRect.Intersection(imageRect);
            if (clippedLogicalRect.Width <= 0 || clippedLogicalRect.Height <= 0)
            {
                return null;
            }

            Rect clippedRect = LogicalToNativeLockRect(clippedLogicalRect).Intersection(new Rect(0, 0, LockWidth, LockHeight));
            if (clippedRect.Width <= 0 || clippedRect.Height <= 0)
            {
                return null;
            }

            if (LockCount == 0)
            {
                var pixels = new int[checked(LockWidth * LockHeight)];
                GraphicsDriver.GetImageData(GetRenderSource(), pixels);
                Imaging.PixelBuffer.SwapRedBlue(pixels);
                staging = pixels;
            }
            this.LockCount++;
            this.LockInfo = new DeviceImageLockInfo
            {
                LockRect = clippedRect,
                Bits = staging,
                Pitch = LockWidth * 4
            };
            return this.LockInfo;
        }

        public virtual DeviceImageLockInfo LockBits(Rect lockRect)
        {
            return Lock(lockRect);
        }

        public virtual void Unlock()
        {
            if (this.LockCount <= 0)
            {
                return;
            }

            this.LockCount--;
            if (this.LockCount == 0)
            {
                this.LockInfo = null;
                var pixels = staging;
                staging = null;
                Imaging.PixelBuffer.SwapRedBlue(pixels);
                GraphicsDriver.SetImageData(GetRenderSource(), pixels);
            }
        }

        public override void Dispose()
        {
            staging = null;
            LockInfo = null;
            LockCount = 0;
            NativeImageData = null;
        }

        public virtual void UnlockBits()
        {
            Unlock();
        }
    }
}
