using System;

namespace WindEngine
{
    public class ScreenScales
    {
        /// <summary>
        ///     original screen height.
        /// </summary>
        public int Height;
        public float ScaleFactor = 1.0f;
        public int TransX;
        public int TransY;
        public int VirtualHeight;
        public int VirtualWidth;
        /// <summary>
        ///     original screen width.
        /// </summary>
        public int Width;
        private float renderOffsetX;
        private float renderOffsetY;
        public float TranslationX => this.TransX + renderOffsetX;
        public float TranslationY => this.TransY + renderOffsetY;
        public float ScaleRatioX { get; private set; } = 1f;
        public float ScaleRatioY { get; private set; } = 1f;
        public float ScaleRatioMin => this.ScaleFactor;
        public int StretchPercent { get; private set; }
        internal Rect LogicalClipBounds { get; private set; }

        internal void MapToRenderTarget(ScreenScales output, int width, int height, int outputWidth, int outputHeight)
        {
            // Keep fractional offsets so letterbox boundaries and input coordinates still meet after upscaling.
            float x = (float)width / outputWidth, y = (float)height / outputHeight;
            Width = width;
            Height = height;
            ScaleRatioX = output.ScaleRatioX * x;
            ScaleRatioY = output.ScaleRatioY * y;
            renderOffsetX = output.TranslationX * x;
            renderOffsetY = output.TranslationY * y;
        }

        public void Init(int screenWidth, int screenHeight, int virtualWidth, int virtualHeight, int stretchPercent = 0)
        {
            screenWidth = Math.Max(1, screenWidth);
            screenHeight = Math.Max(1, screenHeight);
            virtualWidth = Math.Max(1, virtualWidth);
            virtualHeight = Math.Max(1, virtualHeight);
            StretchPercent = Math.Clamp(stretchPercent, 0, 100);
            double W, H;
            if (screenHeight * virtualWidth >= screenWidth * virtualHeight)
            {
                W = screenWidth;
                H = virtualHeight * screenWidth / (double)virtualWidth;
                this.TransX = 0;
                this.TransY = (int)((screenHeight - H) / 2);
                this.ScaleFactor = (float)W / virtualWidth;
            }
            else
            {
                W = virtualWidth * screenHeight / (double)virtualHeight;
                H = screenHeight;
                this.TransX = (int)((screenWidth - W) / 2);
                this.TransY = 0;
                this.ScaleFactor = (float)H / virtualHeight;
            }

            this.Width = screenWidth;
            this.Height = screenHeight;
            this.VirtualWidth = (int)Math.Ceiling(screenWidth / this.ScaleFactor);
            this.VirtualHeight = (int)Math.Ceiling(screenHeight / this.ScaleFactor);
            ScaleRatioX = this.ScaleFactor;
            ScaleRatioY = this.ScaleFactor;
            if (StretchPercent > 0)
            {
                // 从实际屏幕比例连续过渡到 4:3；窄屏扩展高度，宽屏扩展宽度。
                double screenAspect = (double)screenWidth / screenHeight;
                double aspect = StretchPercent == 100 ? 4.0 / 3.0 : screenAspect + (4.0 / 3.0 - screenAspect) * StretchPercent / 100.0;
                double width = Math.Max(virtualWidth, virtualHeight * aspect);
                double height = Math.Max(virtualHeight, virtualWidth / aspect);
                ScaleRatioX = (float)(screenWidth / width);
                ScaleRatioY = (float)(screenHeight / height);
                this.ScaleFactor = Math.Min(ScaleRatioX, ScaleRatioY);
                this.TransX = (int)((screenWidth - virtualWidth * (double)ScaleRatioX) / 2);
                this.TransY = (int)((screenHeight - virtualHeight * (double)ScaleRatioY) / 2);
                this.VirtualWidth = (int)Math.Ceiling(width);
                this.VirtualHeight = (int)Math.Ceiling(height);
            }

            UpdateLogicalClipBounds();
        }

        public void Init(int screenWidth, int screenHeight, int virtualWidth, int virtualHeight, int transX, int transY)
        {
            StretchPercent = 0;
            this.ScaleFactor = Math.Min((float)screenHeight / virtualHeight, (float)screenWidth / virtualWidth);
            this.TransX = transX;
            this.TransY = transY;
            this.Width = screenWidth;
            this.Height = screenHeight;
            this.VirtualWidth = (int)Math.Ceiling(screenWidth / this.ScaleFactor);
            this.VirtualHeight = (int)Math.Ceiling(screenHeight / this.ScaleFactor);
            ScaleRatioX = this.ScaleFactor;
            ScaleRatioY = this.ScaleFactor;
            UpdateLogicalClipBounds();
        }

        private void UpdateLogicalClipBounds()
        {
            int left = (int)MathF.Floor(InvMapTouchX(0f));
            int top = (int)MathF.Floor(InvMapTouchY(0f));
            int right = (int)MathF.Ceiling(InvMapTouchX(this.Width));
            int bottom = (int)MathF.Ceiling(InvMapTouchY(this.Height));
            Rect viewport = new(left, top, right - left, bottom - top);
            // 部分绘制在应用相机缩放和平移前裁剪，余量也要按逻辑视口的宽高计算。
            LogicalClipBounds = viewport.Inflate(viewport.Width / 2, viewport.Height / 2);
        }

        public FPoint InvMapTouch(FPoint point)
        {
            return new FPoint(InvMapTouchX((float)point.X), InvMapTouchY((float)point.Y));
        }

        public float InvMapTouchX(float x)
        {
            return (x - this.TransX) / ScaleRatioX;
        }

        public float InvMapTouchY(float y)
        {
            return (y - this.TransY) / ScaleRatioY;
        }

        public void Scale(ref Rect inRect)
        {
            inRect = EnclosingPixels(inRect.X, inRect.Y, inRect.X + inRect.Width, inRect.Y + inRect.Height, this);
        }

        internal static Rect EnclosingPixels(double left, double top, double right, double bottom, ScreenScales scales)
        {
            double sx = scales?.ScaleRatioX ?? 1, sy = scales?.ScaleRatioY ?? 1;
            double tx = scales?.TranslationX ?? 0, ty = scales?.TranslationY ?? 0;
            int x = (int)Math.Floor(left * sx + tx), y = (int)Math.Floor(top * sy + ty);
            return new(x, y, Math.Max(0, (int)Math.Ceiling(right * sx + tx) - x),
                Math.Max(0, (int)Math.Ceiling(bottom * sy + ty) - y));
        }

        public Rect Scale(Rect inRect)
        {
            Scale(ref inRect);
            return inRect;
        }

        public void InvScale(ref Rect inRect)
        {
            inRect.X = (int)Math.Round((inRect.X - TranslationX) / ScaleRatioX);
            inRect.Y = (int)Math.Round((inRect.Y - TranslationY) / ScaleRatioY);
            inRect.Width = (int)Math.Round(inRect.Width / ScaleRatioX);
            inRect.Height = (int)Math.Round(inRect.Height / ScaleRatioY);
        }

        public Rect InvScale(Rect inRect)
        {
            InvScale(ref inRect);
            return inRect;
        }
    }
}
