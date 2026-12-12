using WindEngine.Graphics.Drawing;
using System;

namespace WindEngine.Graphics.Rendering
{
    public enum ScreenScaleMode
    {
        Expand,
        Fit,
        Cover,
        MatchWidth,
        MatchHeight,
        Stretch,
        Fixed
    }

    /// <summary>One screen mapping for the whole app. Omitted design dimensions use the host's design size.</summary>
    public sealed record ScreenScaleOptions(ScreenScaleMode Mode, int? DesignWidth = null, int? DesignHeight = null,
        float FixedScale = 1f, Color? BarColor = null);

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
        private FRect? contentPixels;
        /// <summary>The region occupied by this viewport in drawable pixels.</summary>
        public FRect ContentPixels => contentPixels ?? new FRect(0, 0, Width, Height);
        internal bool UsesExplicitMode => contentPixels.HasValue;
        internal bool ClipsToContent => contentPixels is { } pixels && pixels != new FRect(0, 0, Width, Height);
        internal Color BarColor { get; private set; } = Color.Black;
        internal Rect LogicalClipBounds { get; private set; }

        internal void MapToRenderTarget(ScreenScales output, int width, int height, FRect outputArea)
        {
            float x = (float)(width / outputArea.Width), y = (float)(height / outputArea.Height);
            Width = width;
            Height = height;
            ScaleRatioX = output.ScaleRatioX * x;
            ScaleRatioY = output.ScaleRatioY * y;
            renderOffsetX = (float)(output.TranslationX - outputArea.X) * x;
            renderOffsetY = (float)(output.TranslationY - outputArea.Y) * y;
        }

        /// <summary>Maps drawable pixels to app coordinates using the selected scale mode.</summary>
        public void Init(int screenWidth, int screenHeight, int virtualWidth, int virtualHeight, ScreenScaleOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            int width = Math.Max(1, screenWidth), height = Math.Max(1, screenHeight);
            FRect window = new(0, 0, width, height);
            if (options.Mode == ScreenScaleMode.Fixed)
            {
                float scale = options.FixedScale;
                if (!float.IsFinite(scale) || scale <= 0 || Math.Max(width, height) / (double)scale > int.MaxValue / 2)
                    throw new ArgumentOutOfRangeException(nameof(options), "Fixed scale must produce a representable logical viewport.");
                Configure(width, height, scale, scale, 0, 0, window, Color.Black);
                return;
            }

            int designWidth = options.DesignWidth ?? Math.Max(1, virtualWidth);
            int designHeight = options.DesignHeight ?? Math.Max(1, virtualHeight);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(designWidth);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(designHeight);
            double xRatio = (double)width / designWidth, yRatio = (double)height / designHeight;
            double scaleRatio = options.Mode switch
            {
                ScreenScaleMode.Expand or ScreenScaleMode.Fit or ScreenScaleMode.Stretch => Math.Min(xRatio, yRatio),
                ScreenScaleMode.Cover => Math.Max(xRatio, yRatio),
                ScreenScaleMode.MatchWidth => xRatio,
                ScreenScaleMode.MatchHeight => yRatio,
                _ => throw new ArgumentOutOfRangeException(nameof(options), "Unknown screen scale mode.")
            };
            double sx = options.Mode == ScreenScaleMode.Stretch ? xRatio : scaleRatio;
            double sy = options.Mode == ScreenScaleMode.Stretch ? yRatio : scaleRatio;
            double mappedWidth = sx == xRatio ? width : designWidth * sx;
            double mappedHeight = sy == yRatio ? height : designHeight * sy;
            double left = (width - mappedWidth) / 2, top = (height - mappedHeight) / 2;
            FRect content = options.Mode == ScreenScaleMode.Fit ? new(left, top, mappedWidth, mappedHeight) : window;
            Configure(width, height, sx, sy, left, top, content, options.BarColor ?? Color.Black);
        }

        private void Configure(int width, int height, double sx, double sy, double x, double y, FRect content, Color barColor)
        {
            Width = width;
            Height = height;
            ScaleRatioX = (float)sx;
            ScaleRatioY = (float)sy;
            ScaleFactor = Math.Min(ScaleRatioX, ScaleRatioY);
            TransX = (int)x;
            TransY = (int)y;
            renderOffsetX = (float)(x - TransX);
            renderOffsetY = (float)(y - TransY);
            this.contentPixels = content;
            BarColor = barColor;
            VirtualWidth = (int)Math.Min(int.MaxValue, Math.Ceiling(content.Width / sx));
            VirtualHeight = (int)Math.Min(int.MaxValue, Math.Ceiling(content.Height / sy));
            StretchPercent = 0;
            UpdateLogicalClipBounds();
        }

        public void Init(int screenWidth, int screenHeight, int virtualWidth, int virtualHeight, int stretchPercent = 0)
        {
            contentPixels = null;
            renderOffsetX = renderOffsetY = 0;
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
            contentPixels = null;
            renderOffsetX = renderOffsetY = 0;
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

        /// <summary>Converts a drawable position inside the content region to logical coordinates.</summary>
        public bool TryMapPoint(FPoint pixel, out FPoint logical)
        {
            if (!ContentPixels.Contains(pixel))
            {
                logical = default;
                return false;
            }

            logical = new((pixel.X - TranslationX) / ScaleRatioX, (pixel.Y - TranslationY) / ScaleRatioY);
            return true;
        }

        public float InvMapTouchX(float x)
        {
            return (x - TranslationX) / ScaleRatioX;
        }

        public float InvMapTouchY(float y)
        {
            return (y - TranslationY) / ScaleRatioY;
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
