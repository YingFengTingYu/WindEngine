using UIKit;
using WindEngine.UI.Geometry;

namespace WindEngine;

internal static class AppleWindowSafeArea
{
    internal static UiThickness GetInsets(UIView view, int drawableWidth, int drawableHeight)
    {
        var bounds = view.Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0) return UiThickness.Zero;

        var insets = view.SafeAreaInsets;
        double scaleX = drawableWidth / bounds.Width;
        double scaleY = drawableHeight / bounds.Height;
        return new UiThickness((float)(insets.Left * scaleX), (float)(insets.Top * scaleY),
            (float)(insets.Right * scaleX), (float)(insets.Bottom * scaleY));
    }
}
