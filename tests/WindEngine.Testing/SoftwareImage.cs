using System;

namespace WindEngine
{
    internal sealed partial class SoftwareImage : DeviceImage
    {
        private readonly SoftwareImage owner;
        private bool disposed;
        internal static SoftwareImage RequireImage(Image image)
        {
            if (image?.IsDisposed == true || image?.GetRenderSource() is not SoftwareImage result || result.IsDisposed)
            {
                throw new ArgumentException("A live software image is required.", nameof(image));
            }

            return result;
        }

        public SoftwareImage(SoftwareGraphicsDriver driver, int width, int height)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
            _ = checked(width * height);
            Create(width, height);
            this.GraphicsDriver = driver;
        }

        public SoftwareImage(SoftwareGraphicsDriver driver, SoftwareImage owner, int s, int t, int width, int height) : base(width, height)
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
            base.Dispose();
        }
    }
}
