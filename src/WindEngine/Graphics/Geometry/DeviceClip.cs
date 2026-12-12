using WindEngine.Graphics.Rendering;

namespace WindEngine.Graphics.Geometry
{
    internal static class DeviceClip
    {
        internal static Rect Map(RenderContext context, Rect clipRect, RenderTargetBinding target, Transform2D? transform, int? width = null, int? height = null)
        {
            if (context.GetTargetScales(target) is { } scales)
            {
                clipRect = TransformRect(clipRect, transform);
                scales.Scale(ref clipRect);
                if (width.HasValue && height.HasValue)
                    return clipRect.Intersection(new Rect(0, 0, width.Value, height.Value));
            }

            return clipRect.Intersection(new Rect(0, 0, target.Image?.Width ?? context.ScreenWidth,
                target.Image?.Height ?? context.ScreenHeight));
        }

        private static Rect TransformRect(Rect rect, Transform2D? transform)
        {
            if (!transform.HasValue)
            {
                return rect;
            }

            Transform2D current = transform.Value;
            Vector2 topLeft = current * new Vector2(rect.X, rect.Y);
            Vector2 topRight = current * new Vector2(rect.X + rect.Width, rect.Y);
            Vector2 bottomRight = current * new Vector2(rect.X + rect.Width, rect.Y + rect.Height);
            Vector2 bottomLeft = current * new Vector2(rect.X, rect.Y + rect.Height);
            float minX = Math.Min(Math.Min(topLeft.X, topRight.X), Math.Min(bottomRight.X, bottomLeft.X));
            float minY = Math.Min(Math.Min(topLeft.Y, topRight.Y), Math.Min(bottomRight.Y, bottomLeft.Y));
            float maxX = Math.Max(Math.Max(topLeft.X, topRight.X), Math.Max(bottomRight.X, bottomLeft.X));
            float maxY = Math.Max(Math.Max(topLeft.Y, topRight.Y), Math.Max(bottomRight.Y, bottomLeft.Y));
            int x = (int)Math.Floor(minX);
            int y = (int)Math.Floor(minY);
            return new Rect(x, y, Math.Max(0, (int)Math.Ceiling(maxX) - x), Math.Max(0, (int)Math.Ceiling(maxY) - y));
        }
    }
}
