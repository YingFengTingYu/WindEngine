using System;

namespace WindEngine
{
    internal sealed class HeadlessTexture : DeviceImage
    {
        private readonly HeadlessTexture owner;
        private bool disposed;
        internal int[] Bits { get; private set; }
        internal static HeadlessTexture RequireImage(Image image)
        {
            if (image?.IsDisposed == true || image?.GetRenderSource() is not HeadlessTexture result || result.IsDisposed)
            {
                throw new ArgumentException("A live headless image is required.", nameof(image));
            }

            return result;
        }

        public HeadlessTexture(HeadlessGraphicsDriver driver, int width, int height) : base(width, height)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
            _ = checked(width * height);
            Bits = new Imaging.PixelBuffer(width, height).Pixels;
            this.GraphicsDriver = driver;
        }

        public HeadlessTexture(HeadlessGraphicsDriver driver, HeadlessTexture owner, int s, int t, int width, int height) : base(width, height)
        {
            this.owner = owner;
            this.GraphicsDriver = driver;
            this.Bits = owner.Bits;
            this.ActualWidth = owner.TextureWidth;
            this.ActualHeight = owner.TextureHeight;
            this.S = s;
            this.T = t;
            this.MaxS = Math.Min(this.ActualWidth, s + width);
            this.MaxT = Math.Min(this.ActualHeight, t + height);
        }

        public override bool IsDisposed => this.disposed || this.owner?.IsDisposed == true;
        public override ImageDataLocation DataLocation => IsDisposed ? ImageDataLocation.None : ImageDataLocation.Cpu;

        public override void Dispose()
        {
            this.disposed = true;
            Bits = null;
            base.Dispose();
        }
    }
}
