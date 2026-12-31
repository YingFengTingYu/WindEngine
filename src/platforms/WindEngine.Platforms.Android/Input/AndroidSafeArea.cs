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

        // Before API 30 the IME can raise the system window inset above the stable bar.
        internal static UiThickness LegacyBars(UiThickness system, UiThickness stable) =>
            new(Math.Min(system.Left, stable.Left), Math.Min(system.Top, stable.Top),
                Math.Min(system.Right, stable.Right), Math.Min(system.Bottom, stable.Bottom));

        internal static UiThickness Union(UiThickness a, UiThickness b) =>
            new(Math.Max(a.Left, b.Left), Math.Max(a.Top, b.Top),
                Math.Max(a.Right, b.Right), Math.Max(a.Bottom, b.Bottom));

        // Root insets and corner centers share window coordinates. A view that
        // starts inside a system bar only needs to avoid the remaining overlap.
        internal static UiThickness ToSurface(UiThickness windowInsets, UiSize window, UiRect surface) =>
            new(Math.Clamp(windowInsets.Left - surface.Left, 0, surface.Width),
                Math.Clamp(windowInsets.Top - surface.Top, 0, surface.Height),
                Math.Clamp(windowInsets.Right - (window.Width - surface.Right), 0, surface.Width),
                Math.Clamp(windowInsets.Bottom - (window.Height - surface.Bottom), 0, surface.Height));

        internal static UiThickness IncludeRoundedCorners(UiThickness insets, UiRect surface,
            UiSize naturalDisplay, int quarterTurns, Corner topLeft, Corner topRight, Corner bottomRight, Corner bottomLeft)
        {
            if (surface.Width <= 0 || surface.Height <= 0)
                return insets;

            // WindowInsets already rotates the four positions (including 180 degrees).
            // Rotate only the axis. The surface aspect ratio can change in split screen.
            bool insetX = (naturalDisplay.Width > naturalDisplay.Height) ^ (quarterTurns is 1 or 3);
            float start = insetX ? insets.Left : insets.Top;
            float end = insetX ? insets.Right : insets.Bottom;
            Include(topLeft, left: true, top: true);
            Include(topRight, left: false, top: true);
            Include(bottomRight, left: false, top: false);
            Include(bottomLeft, left: true, top: false);
            return insetX ? new(start, insets.Top, end, insets.Bottom) : new(insets.Left, start, insets.Right, end);

            void Include(Corner corner, bool left, bool top)
            {
                if (corner.Radius <= 0) return;

                float x = left ? corner.X - surface.Left : surface.Right - corner.X;
                float y = top ? corner.Y - surface.Top : surface.Bottom - corner.Y;
                float depth = insetX ? x : y;
                double distance = insetX ? y - (top ? insets.Top : insets.Bottom)
                                         : x - (left ? insets.Left : insets.Right);
                if (distance <= 0 || depth <= 0) return;

                // Intersect the unchanged long edge of the OS-safe rectangle with
                // the quarter circle. At the tangent the entire radius is needed.
                double radius = corner.Radius;
                double reach = Math.Sqrt(Math.Max(0, radius * radius - distance * distance));
                float required = Math.Min(insetX ? surface.Width : surface.Height, (float)Math.Ceiling(depth - reach));
                if (insetX ? left : top) start = Math.Max(start, required);
                else end = Math.Max(end, required);
            }
        }
    }
}
