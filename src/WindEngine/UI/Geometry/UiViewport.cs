using WindEngine.Display;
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
        internal static UiRect? CalculateSafeArea(Viewport viewport, UiThickness insets)
        {
            if (insets == UiThickness.Zero) return null;
            FRect content = viewport.ContentPixels;
            int width = viewport.PixelWidth, height = viewport.PixelHeight;
            double left = Math.Clamp(Inset(insets.Left), content.X, content.X + content.Width);
            double top = Math.Clamp(Inset(insets.Top), content.Y, content.Y + content.Height);
            double right = Math.Clamp(width - Inset(insets.Right), left, content.X + content.Width);
            double bottom = Math.Clamp(height - Inset(insets.Bottom), top, content.Y + content.Height);
            if (left == content.X && top == content.Y && right == content.X + content.Width && bottom == content.Y + content.Height)
                return null;

            return ToUiRect(viewport.Transform.PixelsToLogical(new FRect(left, top, right - left, bottom - top)));

            static double Inset(float value) => float.IsFinite(value) ? Math.Max(0, value) : 0;
        }

        internal static UiRect ToUiRect(FRect bounds) =>
            new((float)bounds.X, (float)bounds.Y, (float)bounds.Width, (float)bounds.Height);

        public static bool TryGetCurrentScreenBounds(UiServices? services, out UiRect bounds)
        {
            bounds = services == null ? UiRect.Empty : ToUiRect(services.Viewport.LogicalBounds);
            return bounds.Width > 0f && bounds.Height > 0f;
        }
    }
}
