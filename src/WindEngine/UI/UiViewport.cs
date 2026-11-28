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
