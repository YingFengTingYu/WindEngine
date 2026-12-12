using WindEngine.Graphics.Rendering;
using WindEngine.UI.Core;

namespace WindEngine.UI.Geometry
{
    public readonly record struct UiViewport(UiPoint WidgetOrigin, UiSize Size)
    {
        public static UiViewport Empty { get; } = new(UiPoint.Zero, UiSize.Zero);
        public UiRect ScreenBounds => new(0f, 0f, Size.Width, Size.Height);
        public UiRect WidgetBounds => new(WidgetOrigin.X, WidgetOrigin.Y, Size.Width, Size.Height);

        public UiPoint WidgetToRoot(UiPoint point, float keyboardOffset = 0)
        {
            return new UiPoint(point.X - WidgetOrigin.X, point.Y - WidgetOrigin.Y - keyboardOffset);
        }

        public UiPoint RootToWidget(UiPoint point, float keyboardOffset = 0)
        {
            return new UiPoint(point.X + WidgetOrigin.X, point.Y + WidgetOrigin.Y + keyboardOffset);
        }

        // A null constraint allows roots that manage their own viewport to keep their original bounds.
        internal static UiRect? CalculateSafeArea(ScreenScales scales, UiThickness insets)
        {
            if (scales.Width <= 0 || scales.Height <= 0 || insets == UiThickness.Zero)
                return null;

            float left = ClampInset(insets.Left, scales.Width);
            float top = ClampInset(insets.Top, scales.Height);
            float right = Math.Max(left, scales.Width - ClampInset(insets.Right, scales.Width));
            float bottom = Math.Max(top, scales.Height - ClampInset(insets.Bottom, scales.Height));
            bool clipped = scales.ClipsToContent;
            if (clipped)
            {
                FRect content = scales.ContentPixels;
                float contentLeft = (float)content.X, contentTop = (float)content.Y;
                float contentRight = (float)(content.X + content.Width), contentBottom = (float)(content.Y + content.Height);
                left = Math.Clamp(left, contentLeft, contentRight);
                top = Math.Clamp(top, contentTop, contentBottom);
                right = Math.Clamp(right, contentLeft, contentRight);
                bottom = Math.Clamp(bottom, contentTop, contentBottom);
                if (left == contentLeft && top == contentTop && right == contentRight && bottom == contentBottom)
                    return null;
            }
            if (left == 0 && top == 0 && right == scales.Width && bottom == scales.Height)
                return null;

            float x = scales.InvMapTouchX(left);
            float y = scales.InvMapTouchY(top);
            return new UiRect(x, y, scales.InvMapTouchX(right) - x, scales.InvMapTouchY(bottom) - y);
        }

        private static float ClampInset(float value, int length)
            => float.IsFinite(value) ? Math.Clamp(value, 0, length) : 0;

        internal static UiRect GetContentBounds(ScreenScales scales)
        {
            FRect pixels = scales.ContentPixels;
            float left = scales.InvMapTouchX((float)pixels.X), top = scales.InvMapTouchY((float)pixels.Y);
            float right = scales.InvMapTouchX((float)(pixels.X + pixels.Width));
            float bottom = scales.InvMapTouchY((float)(pixels.Y + pixels.Height));
            return new UiRect(Math.Min(left, right), Math.Min(top, bottom), Math.Abs(right - left), Math.Abs(bottom - top));
        }

        public static bool TryGetCurrentScreenBounds(UiServices Services, out UiRect bounds)
        {
            ScreenScales screenScales = Services?.ScreenScales;
            if (screenScales != null && screenScales.Width > 0 && screenScales.Height > 0 && System.Math.Abs(screenScales.ScaleRatioMin) > 0.0001f)
            {
                bounds = GetContentBounds(screenScales);
                return bounds.Width > 0f && bounds.Height > 0f;
            }

            bounds = UiRect.Empty;
            return false;
        }
    }
}
