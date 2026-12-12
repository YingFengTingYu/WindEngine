using WindEngine.Graphics.Imaging;
using System;

namespace WindEngine
{
    internal sealed class HeadlessTexture : DeviceImage
    {
        internal int[] Bits { get; private set; }
        internal static HeadlessTexture RequireImage(Image image)
        {
            if (image?.IsDisposed == true || image?.GetRenderSource() is not HeadlessTexture result || result.IsDisposed)
            {
                throw new ArgumentException("A live headless image is required.", nameof(image));
            }

            return result;
        }

        public HeadlessTexture(HeadlessGraphicsDriver driver, int width, int height, bool renderTarget = false)
            : base(driver, width, height, renderTarget) => Bits = new int[checked(width * height)];

        public override bool IsDisposed => base.IsDisposed || ((HeadlessGraphicsDriver)GraphicsDriver).IsDisposed;
        public override ImageDataLocation DataLocation => IsDisposed ? ImageDataLocation.None : ImageDataLocation.Cpu;
        protected override void ReleaseResource() => Bits = null;
    }
}
