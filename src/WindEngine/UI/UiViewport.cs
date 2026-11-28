namespace WindEngine.UI
{
    public readonly record struct UiViewport(UiPoint WidgetOrigin, UiSize Size)
    {
        public static UiViewport Empty { get; } = new(UiPoint.Zero, UiSize.Zero);
        public UiRect ScreenBounds => new(0f, 0f, Size.Width, Size.Height);
        public UiRect WidgetBounds => new(WidgetOrigin.X, WidgetOrigin.Y, Size.Width, Size.Height);

        public UiPoint WidgetToScreen(UiPoint point)
        {
            return new UiPoint(point.X - WidgetOrigin.X, point.Y - WidgetOrigin.Y);
        }

        public UiPoint ScreenToWidget(UiPoint point)
        {
            return new UiPoint(point.X + WidgetOrigin.X, point.Y + WidgetOrigin.Y);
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
            if (left == 0 && top == 0 && right == scales.Width && bottom == scales.Height)
                return null;

            float x = scales.InvMapTouchX(left);
            float y = scales.InvMapTouchY(top);
            return new UiRect(x, y, scales.InvMapTouchX(right) - x, scales.InvMapTouchY(bottom) - y);
        }

        private static float ClampInset(float value, int length)
            => float.IsFinite(value) ? Math.Clamp(value, 0, length) : 0;

        public static bool TryGetCurrentScreenBounds(UiServices Services, out UiRect bounds)
        {
            ScreenScales screenScales = Services?.ScreenScales;
            if (screenScales != null && screenScales.Width > 0 && screenScales.Height > 0 && System.Math.Abs(screenScales.ScaleRatioMin) > 0.0001f)
            {
                float left = screenScales.InvMapTouchX(0f);
                float top = screenScales.InvMapTouchY(0f);
                float right = screenScales.InvMapTouchX(screenScales.Width);
                float bottom = screenScales.InvMapTouchY(screenScales.Height);
                float x = System.Math.Min(left, right);
                float y = System.Math.Min(top, bottom);
                bounds = new UiRect(x, y, System.Math.Abs(right - left), System.Math.Abs(bottom - top));
                return bounds.Width > 0f && bounds.Height > 0f;
            }

            bounds = UiRect.Empty;
            return false;
        }
    }
}
