using WindEngine.Input;
namespace WindEngine.Platforms.tvOS
{
    using CoreGraphics;
    using Foundation;
    using WindEngine;
    using UIKit;
    using CGPoint = CoreGraphics.CGPoint;

    // UIKit 覆盖层共用于 Metal/GLKView，不参与命中测试或焦点导航。
    internal sealed class TVOSPointerCursor : UIView
    {
        private UIImage? image;
        private int pixelWidth = 32;
        private int pixelHeight = 32;
        private int hotSpotX;
        private int hotSpotY;
        public TVOSPointerCursor()
        {
            Opaque = false;
            UserInteractionEnabled = false;
            Hidden = true;
            BackgroundColor = UIColor.Clear;
            ContentMode = UIViewContentMode.Redraw;
        }

        public void SetSystemCursor(MouseCursorType type)
        {
            image?.Dispose();
            image = null;
            pixelWidth = pixelHeight = 32;
            hotSpotX = hotSpotY = 0;
            SetNeedsDisplay();
        }

        public void SetRgba(byte[] rgba, int width, int height, int x, int y)
        {
            using NSData data = NSData.FromArray(rgba);
            using CGDataProvider provider = new(data);
            using CGColorSpace colorSpace = CGColorSpace.CreateDeviceRGB();
            using CGImage bitmap = new(width, height, 8, 32, width * 4, colorSpace, CGBitmapFlags.ByteOrderDefault | CGBitmapFlags.Last, provider, null, false, CGColorRenderingIntent.Default);
            SetImage(UIImage.FromImage(bitmap), width, height);
            hotSpotX = x;
            hotSpotY = y;
        }

        private void SetImage(UIImage? value, int width, int height)
        {
            image?.Dispose();
            image = value;
            pixelWidth = width;
            pixelHeight = height;
            SetNeedsDisplay();
        }

        public void Update(InputPoint position, bool visible, UIView host, int drawableWidth, int drawableHeight)
        {
            Hidden = !visible;
            if (!visible)
            {
                return;
            }

            double scaleX = host.Bounds.Width / Math.Max(1, drawableWidth);
            double scaleY = host.Bounds.Height / Math.Max(1, drawableHeight);
            Frame = new CGRect((position.X - hotSpotX) * scaleX, (position.Y - hotSpotY) * scaleY, pixelWidth * scaleX, pixelHeight * scaleY);
            host.BringSubviewToFront(this);
        }

        public override void Draw(CGRect rect)
        {
            if (image != null)
            {
                image.Draw(Bounds);
                return;
            }

            // 资源尚未载入或选择“系统光标”时也必须有可见指针。
            CGContext? context = UIGraphics.GetCurrentContext();
            if (context == null)
            {
                return;
            }

            context.SaveState();
            context.ScaleCTM(Bounds.Width / 32, Bounds.Height / 32);
            using UIBezierPath path = new();
            path.MoveTo(new CGPoint(1, 1));
            path.AddLineTo(new CGPoint(1, 25));
            path.AddLineTo(new CGPoint(7, 19));
            path.AddLineTo(new CGPoint(12, 30));
            path.AddLineTo(new CGPoint(17, 28));
            path.AddLineTo(new CGPoint(12, 17));
            path.AddLineTo(new CGPoint(22, 17));
            path.ClosePath();
            UIColor.White.SetFill();
            UIColor.Black.SetStroke();
            path.LineWidth = 2;
            path.Fill();
            path.Stroke();
            context.RestoreState();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                image?.Dispose();
                image = null;
            }

            base.Dispose(disposing);
        }
    }
}
