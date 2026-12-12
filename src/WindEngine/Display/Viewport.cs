using WindEngine.Graphics.Drawing;
using Vec2 = System.Numerics.Vector2;

namespace WindEngine.Display;

public enum ScreenScaleMode { Expand, Fit, Cover, MatchWidth, MatchHeight, Stretch, Fixed }

/// <summary>Omitted design dimensions use the host design size. Offset is added in drawable pixels.</summary>
public sealed record ScreenScaleOptions(ScreenScaleMode Mode, int? DesignWidth = null, int? DesignHeight = null,
    float FixedScale = 1f, Color? BarColor = null, Point Offset = default);

/// <summary>Immutable window geometry, independent of frame resolution and offscreen targets.</summary>
public sealed class Viewport
{
    public int PixelWidth { get; }
    public int PixelHeight { get; }
    public ViewportTransform Transform { get; }
    public FRect ContentPixels { get; }
    public FRect LogicalBounds { get; }
    public Rect EnclosingLogicalBounds { get; }
    internal FRect LayoutBounds { get; }
    public bool HasBars => BarColor.HasValue;
    internal Color? BarColor { get; }

    private Viewport(int width, int height, ViewportTransform transform, FRect content, Color? barColor, bool snapLayout)
    {
        PixelWidth = width;
        PixelHeight = height;
        Transform = transform;
        ContentPixels = content;
        BarColor = barColor;
        LogicalBounds = transform.PixelsToLogical(content);
        var bounds = LogicalBounds;
        EnclosingLogicalBounds = ViewportTransform.Enclose(bounds.X, bounds.Y, bounds.X + bounds.Width, bounds.Y + bounds.Height);
        LayoutBounds = snapLayout ? EnclosingLogicalBounds : bounds;
    }

    /// <summary>Rejects the bars and the exclusive right and bottom edges. Use Transform for captured drags.</summary>
    public bool TryPixelsToLogical(double x, double y, out Vec2 logical)
    {
        bool inside = ContentPixels.Contains(x, y);
        logical = inside ? Transform.PixelsToLogical(x, y) : default;
        return inside;
    }

    public static Viewport Create(int pixelWidth, int pixelHeight, int logicalWidth, int logicalHeight,
        ScreenScaleOptions options = null)
    {
        int width = Math.Max(1, pixelWidth), height = Math.Max(1, pixelHeight);
        FRect window = new(0, 0, width, height);
        Point offset = options?.Offset ?? default;
        var mode = options?.Mode ?? ScreenScaleMode.Expand;
        if (mode == ScreenScaleMode.Fixed)
        {
            double scale = options.FixedScale;
            if (!double.IsFinite(scale) || scale <= 0 || Math.Max(width, height) / scale > int.MaxValue / 2)
                throw new ArgumentOutOfRangeException(nameof(options), "Fixed scale must produce a representable logical viewport.");
            return new(width, height, new(scale, scale, offset.X, offset.Y), window, null, false);
        }

        int designWidth = options?.DesignWidth ?? Math.Max(1, logicalWidth);
        int designHeight = options?.DesignHeight ?? Math.Max(1, logicalHeight);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(designWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(designHeight);
        double xRatio = (double)width / designWidth, yRatio = (double)height / designHeight;
        double uniform = mode switch
        {
            ScreenScaleMode.Expand or ScreenScaleMode.Fit or ScreenScaleMode.Stretch => Math.Min(xRatio, yRatio),
            ScreenScaleMode.Cover => Math.Max(xRatio, yRatio),
            ScreenScaleMode.MatchWidth => xRatio,
            ScreenScaleMode.MatchHeight => yRatio,
            _ => throw new ArgumentOutOfRangeException(nameof(options), "Unknown screen scale mode.")
        };
        double sx = mode == ScreenScaleMode.Stretch ? xRatio : uniform;
        double sy = mode == ScreenScaleMode.Stretch ? yRatio : uniform;
        double mappedWidth = sx == xRatio ? width : designWidth * sx;
        double mappedHeight = sy == yRatio ? height : designHeight * sy;
        double left = (width - mappedWidth) / 2, top = (height - mappedHeight) / 2;
        // Default games center on integer pixels and lay out over whole logical units.
        if (options == null)
        {
            left = Math.Truncate(left);
            top = Math.Truncate(top);
        }

        FRect content = mode == ScreenScaleMode.Fit ? new(left, top, mappedWidth, mappedHeight) : window;
        return new(width, height, new(sx, sy, left + offset.X, top + offset.Y), content,
            content == window ? null : options?.BarColor ?? Color.Black, options == null);
    }
}
