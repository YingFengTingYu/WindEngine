using Vec2 = System.Numerics.Vector2;

namespace WindEngine.Display;

/// <summary>Axis-aligned mapping between logical coordinates and drawable pixels. Points are never clamped.</summary>
public sealed record ViewportTransform
{
    public static ViewportTransform Identity { get; } = new(1, 1, 0, 0);
    public double ScaleX { get; }
    public double ScaleY { get; }
    public double OffsetX { get; }
    public double OffsetY { get; }

    internal ViewportTransform(double scaleX, double scaleY, double offsetX, double offsetY)
        => (ScaleX, ScaleY, OffsetX, OffsetY) = (scaleX, scaleY, offsetX, offsetY);

    public Vec2 LogicalToPixels(double x, double y) =>
        new((float)(x * ScaleX + OffsetX), (float)(y * ScaleY + OffsetY));

    public Vec2 PixelsToLogical(double x, double y) =>
        new((float)((x - OffsetX) / ScaleX), (float)((y - OffsetY) / ScaleY));

    /// <summary>Round the two projected edges outwards, including partially covered pixels.</summary>
    public Rect LogicalToPixelBounds(FRect rect) =>
        Enclose(rect.X * ScaleX + OffsetX, rect.Y * ScaleY + OffsetY,
            (rect.X + rect.Width) * ScaleX + OffsetX, (rect.Y + rect.Height) * ScaleY + OffsetY);

    internal FRect PixelsToLogical(FRect rect) =>
        new((rect.X - OffsetX) / ScaleX, (rect.Y - OffsetY) / ScaleY, rect.Width / ScaleX, rect.Height / ScaleY);

    internal static Rect Enclose(double left, double top, double right, double bottom)
    {
        // Exact design edges can differ by a few ulps after a division and multiplication.
        static double Snap(double x) => Math.Abs(x - Math.Round(x)) < 1e-9 ? Math.Round(x) : x;
        int x = (int)Math.Floor(Snap(left)), y = (int)Math.Floor(Snap(top));
        return new(x, y, Math.Max(0, (int)Math.Ceiling(Snap(right)) - x), Math.Max(0, (int)Math.Ceiling(Snap(bottom)) - y));
    }
}
