using WindEngine.UI.Geometry;

namespace WindEngine.Platforms.macOS
{
    internal static class MacOSScreenSafeArea
    {
        // AppKit rectangles have a bottom-left origin and are measured in points.
        // The resulting insets are relative to the drawable and measured in pixels.
        internal static UiThickness ToDrawable(UiRect screen, UiThickness screenInsets, UiRect content,
            int drawableWidth, int drawableHeight)
        {
            if (screenInsets == UiThickness.Zero || content.Width <= 0 || content.Height <= 0 ||
                drawableWidth <= 0 || drawableHeight <= 0 ||
                content.Right <= screen.Left || content.Left >= screen.Right ||
                content.Bottom <= screen.Top || content.Top >= screen.Bottom)
                return UiThickness.Zero;

            float sx = drawableWidth / content.Width, sy = drawableHeight / content.Height;
            return new(
                Inset(screen.Left + screenInsets.Left - content.Left, screenInsets.Left, content.Width, sx),
                Inset(content.Bottom - (screen.Bottom - screenInsets.Top), screenInsets.Top, content.Height, sy),
                Inset(content.Right - (screen.Right - screenInsets.Right), screenInsets.Right, content.Width, sx),
                Inset(screen.Top + screenInsets.Bottom - content.Top, screenInsets.Bottom, content.Height, sy));

            static float Inset(float overlap, float screenInset, float size, float scale) =>
                screenInset > 0 ? Math.Clamp(overlap, 0, size) * scale : 0;
        }
    }
}
