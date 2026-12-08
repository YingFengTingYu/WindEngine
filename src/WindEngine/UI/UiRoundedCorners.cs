namespace WindEngine.UI
{
    // Each rectangle bounds the circle that defines a single corner arc. An empty rectangle
    // means the host did not report that corner. This is separate from straight-edge insets.
    internal readonly record struct UiRoundedCorners(UiRect TopLeft, UiRect TopRight, UiRect BottomRight, UiRect BottomLeft)
    {
        internal UiRoundedCorners ToLogical(ScreenScales scales)
        {
            if (this == default || scales.Width <= 0 || scales.Height <= 0) return default;
            return new(Map(TopLeft), Map(TopRight), Map(BottomRight), Map(BottomLeft));

            UiRect Map(UiRect circle) => circle.Width > 0 && circle.Height > 0
                ? new UiRect(scales.InvMapTouchX(circle.X), scales.InvMapTouchY(circle.Y),
                    circle.Width / scales.ScaleRatioX, circle.Height / scales.ScaleRatioY)
                : default;
        }

        internal UiPoint GetOffset(UiRect bounds, UiRect available, UiSafeAreaEdges ignored)
        {
            var topLeft = (ignored & (UiSafeAreaEdges.Top | UiSafeAreaEdges.Left)) == 0 ? TopLeft : default;
            var topRight = (ignored & (UiSafeAreaEdges.Top | UiSafeAreaEdges.Right)) == 0 ? TopRight : default;
            var bottomRight = (ignored & (UiSafeAreaEdges.Bottom | UiSafeAreaEdges.Right)) == 0 ? BottomRight : default;
            var bottomLeft = (ignored & (UiSafeAreaEdges.Bottom | UiSafeAreaEdges.Left)) == 0 ? BottomLeft : default;
            UiRect candidate = bounds;

            MovePastCorner(topLeft, false, false);
            MovePastCorner(topRight, true, false);
            MovePastCorner(bottomRight, true, true);
            MovePastCorner(bottomLeft, false, true);

            // A large child may not fit, or moving away from one corner can run into another.
            // Keep its authored layout rather than shrinking it or moving it outside the container.
            if (Overlaps(candidate, topLeft, false, false) || Overlaps(candidate, topRight, true, false) ||
                Overlaps(candidate, bottomRight, true, true) || Overlaps(candidate, bottomLeft, false, true))
                return UiPoint.Zero;
            return new(candidate.X - bounds.X, candidate.Y - bounds.Y);

            void MovePastCorner(UiRect circle, bool right, bool bottom)
            {
                if (!Overlaps(candidate, circle, right, bottom)) return;
                float rx = circle.Width * 0.5f, ry = circle.Height * 0.5f;
                float cx = circle.X + rx, cy = circle.Y + ry;
                float x = right ? candidate.Right : candidate.Left;
                float y = bottom ? candidate.Bottom : candidate.Top;

                // Move the offending corner to the inside of the arc's 45-degree point.
                // If one dimension can't move, try clearing the corner along the other axis.
                const float diagonal = 0.7071f;
                float dx = right ? Math.Min(0, cx + rx * diagonal - x) : Math.Max(0, cx - rx * diagonal - x);
                float dy = bottom ? Math.Min(0, cy + ry * diagonal - y) : Math.Max(0, cy - ry * diagonal - y);
                if (TryMove(dx, dy)) return;

                float moveX = cx - x, moveY = cy - y;
                if (Math.Abs(moveX) <= Math.Abs(moveY))
                {
                    if (!TryMove(moveX, 0)) TryMove(0, moveY);
                }
                else if (!TryMove(0, moveY)) TryMove(moveX, 0);
            }

            bool TryMove(float dx, float dy)
            {
                if ((dx < 0 && candidate.Left + dx < available.Left) ||
                    (dx > 0 && candidate.Right + dx > available.Right) ||
                    (dy < 0 && candidate.Top + dy < available.Top) ||
                    (dy > 0 && candidate.Bottom + dy > available.Bottom))
                    return false;
                candidate = candidate with { X = candidate.X + dx, Y = candidate.Y + dy };
                return true;
            }
        }

        private static bool Overlaps(UiRect bounds, UiRect circle, bool right, bool bottom)
        {
            if (circle.Width <= 0 || circle.Height <= 0) return false;
            float rx = circle.Width * 0.5f, ry = circle.Height * 0.5f;
            float cx = circle.X + rx, cy = circle.Y + ry;
            float dx = (right ? bounds.Right - cx : cx - bounds.Left) / rx;
            float dy = (bottom ? bounds.Bottom - cy : cy - bounds.Top) / ry;
            return dx > 0 && dy > 0 && dx * dx + dy * dy > 1f;
        }
    }
}
