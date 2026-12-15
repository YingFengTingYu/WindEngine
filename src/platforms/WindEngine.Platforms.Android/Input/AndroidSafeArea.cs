using WindEngine.UI.Geometry;

namespace WindEngine.Platforms.Android.Input
{
    internal static class AndroidSafeArea
    {
        internal readonly record struct Corner(float X, float Y, float Radius);

        // The system may already have resized or panned the surface above part of the IME.
        internal static int KeyboardOverlap(int viewTop, int viewHeight, int keyboardTop, int stableBottom = 0)
        {
            int overlap = viewTop + viewHeight - keyboardTop;
            return overlap > stableBottom ? Math.Min(viewHeight, overlap) : 0;
        }

        // Coordinates and insets are pixels relative to the surface view.
        internal static UiThickness IncludeRoundedCorners(UiThickness insets, int width, int height,
            Corner topLeft, Corner topRight, Corner bottomRight, Corner bottomLeft)
        {
            if (width <= 0 || height <= 0)
                return insets;

            float left = insets.Left, top = insets.Top, right = insets.Right, bottom = insets.Bottom;
            Include(topLeft, top: true, left: true, ref left, ref top);
            Include(topRight, top: true, left: false, ref right, ref top);
            Include(bottomRight, top: false, left: false, ref right, ref bottom);
            Include(bottomLeft, top: false, left: true, ref left, ref bottom);
            return new UiThickness(left, top, right, bottom);

            void Include(Corner corner, bool top, bool left, ref float horizontal, ref float vertical)
            {
                if (corner.Radius <= 0)
                    return;

                float centerX = left ? corner.X : width - corner.X;
                float centerY = top ? corner.Y : height - corner.Y;
                // Test against the OS rectangle so the result is independent of corner iteration order.
                float dx = centerX - (left ? insets.Left : insets.Right);
                float dy = centerY - (top ? insets.Top : insets.Bottom);
                if (dx <= 0 || dy <= 0 || dx * dx + dy * dy <= corner.Radius * corner.Radius)
                    return;

                // Use the inward 45-degree boundary, rounded conservatively to a pixel.
                float diagonal = corner.Radius * 0.70710677f;
                horizontal = Math.Max(horizontal, MathF.Ceiling(centerX - diagonal));
                vertical = Math.Max(vertical, MathF.Ceiling(centerY - diagonal));
            }
        }
    }
}
