using WindEngine.Display;

namespace WindEngine.Graphics.Rendering;

/// <summary>Logical vertices to the pixels of one GPU target. Unmapped attachments never inherit the camera.</summary>
internal readonly record struct RenderTargetTransform(float ScaleX, float ScaleY, float OffsetX, float OffsetY)
{
    internal static RenderTargetTransform Identity => new(1, 1, 0, 0);

    internal RenderTargetTransform ToClipSpace(int width, int height, bool flipY)
    {
        float y = flipY ? -2f : 2f;
        return new(2f * ScaleX / width, y * ScaleY / height,
            2f * OffsetX / width - 1f, y * OffsetY / height - y * .5f);
    }

    internal static RenderTargetTransform FromOutput(ViewportTransform output, FRect area, int width, int height)
    {
        double sx = width / area.Width, sy = height / area.Height;
        return new((float)(output.ScaleX * sx), (float)(output.ScaleY * sy),
            (float)((output.OffsetX - area.X) * sx), (float)((output.OffsetY - area.Y) * sy));
    }

    internal void Apply(ref float x, ref float y)
    {
        x = x * ScaleX + OffsetX;
        y = y * ScaleY + OffsetY;
    }

    internal static Rect Clip(Rect rect, RenderTargetTransform? mapping, Transform2D? camera, int width, int height)
    {
        Rect target = new(0, 0, width, height);
        if (rect.IsEmpty()) return Rect.Empty;
        if (mapping is not { } map) return rect.Intersection(target);

        // Apply camera and projection before rounding, even for rotated or reflected clips.
        float left = rect.X, top = rect.Y, right = left + rect.Width, bottom = top + rect.Height;
        if (camera is { } m)
        {
            Vector2 a = m * new Vector2(left, top), b = m * new Vector2(right, top);
            Vector2 c = m * new Vector2(left, bottom), d = m * new Vector2(right, bottom);
            left = Math.Min(Math.Min(a.X, b.X), Math.Min(c.X, d.X));
            top = Math.Min(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y));
            right = Math.Max(Math.Max(a.X, b.X), Math.Max(c.X, d.X));
            bottom = Math.Max(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y));
        }
        map.Apply(ref left, ref top);
        map.Apply(ref right, ref bottom);
        return ViewportTransform.Enclose(left, top, right, bottom).Intersection(target);
    }
}
