using V2 = System.Numerics.Vector2;
using V4 = System.Numerics.Vector4;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgImages;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgMaskMath;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgSceneBuilder;

namespace WindEngine.Fonts.ColorGlyphs.Svg;

internal sealed partial class SvgMasks
{
    private enum MaskGeometry { BorderBox, ContentBox, PaddingBox, FillBox, StrokeBox, ViewBox, NoClip }
    private enum MaskTiling { Repeat, NoRepeat, Round, Space }
    private enum MaskFit { Explicit, Contain, Cover }
    private enum MaskAxis { Neither, Horizontal, Vertical, Either }

    internal readonly record struct MaskLength(float Fraction, float Offset, Func<double, double> Expression = null)
    {
        internal float Resolve(float basis) => Expression == null ? Fraction * basis + Offset : MaskFloat(Expression(basis));
        internal float ResolveSize(float basis) => Math.Max(0, Resolve(basis));
        internal MaskLength FromEnd()
        {
            var expression = Expression;
            return expression == null ? new(1 - Fraction, -Offset) : new(0, 0, basis => basis - expression(basis));
        }
    }
    private readonly record struct MaskPosition(MaskLength X, MaskLength Y);
    private readonly record struct MaskRepeat(MaskTiling X, MaskTiling Y);
    private readonly record struct MaskSize(MaskLength? Width, MaskLength? Height, MaskFit Fit = MaskFit.Explicit)
    {
        internal V2 Resolve(V2? natural, V2 area, MaskRepeat repeat)
        {
            float? width = Width?.ResolveSize(area.X), height = Height?.ResolveSize(area.Y);
            V2 size;
            if (natural is { } pixels)
            {
                var scale = area / pixels;
                size = Fit switch
                {
                    MaskFit.Contain => pixels * Math.Min(scale.X, scale.Y),
                    MaskFit.Cover => pixels * Math.Max(scale.X, scale.Y),
                    _ => new(width ?? (height ?? pixels.Y) * pixels.X / pixels.Y,
                        height ?? (width ?? pixels.X) * pixels.Y / pixels.X)
                };
            }
            else size = Fit == MaskFit.Explicit ? new(width ?? area.X, height ?? area.Y) : area;
            if (size.X <= 0 || size.Y <= 0) return default;
            if (repeat.X == MaskTiling.Round)
            {
                size.X = RoundMaskTile(size.X, area.X);
                if (natural is { } image && repeat.Y != MaskTiling.Round && Fit == MaskFit.Explicit && Height == null)
                    size.Y = size.X * image.Y / image.X;
            }
            if (repeat.Y == MaskTiling.Round)
            {
                size.Y = RoundMaskTile(size.Y, area.Y);
                if (natural is { } image && repeat.X != MaskTiling.Round && Fit == MaskFit.Explicit && Width == null)
                    size.X = size.Y * image.X / image.Y;
            }
            return size;
        }

        private static float RoundMaskTile(float size, float area) =>
            (float)(area / Math.Max(1, Math.Round((double)area / size, MidpointRounding.AwayFromZero)));
    }

    private readonly record struct MaskTile(float Start, float Size, float Period)
    {
        internal static MaskTile Place(float origin, float area, float size, MaskLength position, MaskTiling repeat)
        {
            if (repeat == MaskTiling.Space)
            {
                double count = Math.Floor((double)area / size);
                if (count >= 2) return new(origin, size, (float)((area - size) / (count - 1)));
            }
            return new(origin + position.Resolve(area - size), size,
                repeat is MaskTiling.Repeat or MaskTiling.Round ? size : 0);
        }

        internal float Coordinate(float value)
        {
            float offset = value - Start;
            if (Period == 0) return offset;
            float remainder = offset % Period;
            return remainder < 0 ? remainder + Period : remainder;
        }
    }

    private MaskLayer BuildImageMaskLayer(MaskLayerStyle style, string color, Node content, Space space)
    {
        var empty = new MaskLayer(Bounds.Empty, null, style.Composite);
        var raster = style.Source.Gradient.HasValue ? null : RasterMaskImage(style.Source.Reference);
        var area = MaskReferenceBox(style.Origin, content, space, positioning: true);
        var extent = area.Max - area.Min;
        if (!float.IsFinite(extent.X) || !float.IsFinite(extent.Y)) return empty;
        V2? natural = raster == null ? null : new V2(raster.Bitmap.Width, raster.Bitmap.Height);
        var size = style.Size.Resolve(natural, extent, style.Repeat);
        if (!float.IsFinite(size.X) || !float.IsFinite(size.Y) || size.X <= 0 || size.Y <= 0) return empty;

        var x = MaskTile.Place(area.Min.X, extent.X, size.X, style.Position.X, style.Repeat.X);
        var y = MaskTile.Place(area.Min.Y, extent.Y, size.Y, style.Position.Y, style.Repeat.Y);
        if (!float.IsFinite(x.Start) || !float.IsFinite(y.Start)) return empty;
        var clip = content.Box.Intersect(MaskReferenceBox(style.Clip, content, space, positioning: false));
        var box = clip.Intersect(new Bounds(
            new(x.Period == 0 ? x.Start : clip.Min.X, y.Period == 0 ? y.Start : clip.Min.Y),
            new(x.Period == 0 ? x.Start + x.Size : clip.Max.X, y.Period == 0 ? y.Start + y.Size : clip.Max.Y)));
        if (!box.HasArea) return empty;

        Func<V2, V4, V4> image = style.Source.Gradient is { } gradient
            ? BuildMaskGradient(gradient, size, color)
            : (p, _) => raster.Sample(p / size * natural.Value, nearest: false);
        return new(box, (p, foreground) =>
        {
            var point = new V2(x.Coordinate(p.X), y.Coordinate(p.Y));
            if (!(point.X >= 0 && point.Y >= 0 && point.X < x.Size && point.Y < y.Size)) return 0;
            var sample = image(point, foreground);
            return style.Mode == MaskMode.Luminance ? MaskLuminance(sample, linear: false) : sample.W;
        }, style.Composite);
    }

    private Raster RasterMaskImage(string reference)
    {
        try
        {
            var raster = images.EmbeddedRaster(reference.Trim());
            if (raster.Pixels.Value.Length != 4 * raster.Bitmap.Width * raster.Bitmap.Height) throw new Unsupported();
            return raster;
        }
        catch (Exception error) when (FontBitmapStrikes.InvalidImage(error))
        {
            throw new Unsupported();
        }
    }

    private static Bounds MaskReferenceBox(MaskGeometry geometry, Node content, Space space, bool positioning) => geometry switch
    {
        MaskGeometry.ViewBox => new(V2.Zero, space.Viewport),
        MaskGeometry.StrokeBox => content.StrokeGeometry,
        MaskGeometry.BorderBox when !positioning => content.StrokeGeometry,
        MaskGeometry.NoClip => content.Box,
        _ => content.Geometry
    };

    private static MaskGeometry ParseMaskGeometry(string token, bool allowNoClip) => token switch
    {
        "border-box" => MaskGeometry.BorderBox,
        "content-box" => MaskGeometry.ContentBox,
        "padding-box" => MaskGeometry.PaddingBox,
        "fill-box" => MaskGeometry.FillBox,
        "stroke-box" => MaskGeometry.StrokeBox,
        "view-box" => MaskGeometry.ViewBox,
        "no-clip" when allowNoClip => MaskGeometry.NoClip,
        _ => throw new Unsupported()
    };

    private static bool IsMaskRepeatToken(string value) => value is "repeat" or "no-repeat" or "round" or "space" or "repeat-x" or "repeat-y";

    private static MaskRepeat ParseMaskRepeat(ReadOnlySpan<string> tokens)
    {
        if (tokens.Length == 1)
        {
            if (BclCompat.ReadAt(tokens,0) == "repeat-x") return new(MaskTiling.Repeat, MaskTiling.NoRepeat);
            if (BclCompat.ReadAt(tokens,0) == "repeat-y") return new(MaskTiling.NoRepeat, MaskTiling.Repeat);
            var repeat = ParseMaskTiling(BclCompat.ReadAt(tokens,0));
            return new(repeat, repeat);
        }
        if (tokens.Length != 2) throw new Unsupported();
        return new(ParseMaskTiling(BclCompat.ReadAt(tokens,0)), ParseMaskTiling(BclCompat.ReadAt(tokens,1)));
    }

    private static MaskTiling ParseMaskTiling(string value) => value switch
    {
        "repeat" => MaskTiling.Repeat,
        "no-repeat" => MaskTiling.NoRepeat,
        "round" => MaskTiling.Round,
        "space" => MaskTiling.Space,
        _ => throw new Unsupported()
    };

    private static bool IsMaskSizeToken(string value) => value is "auto" or "contain" or "cover" || IsMaskLengthToken(value);

    private static MaskSize ParseMaskSize(ReadOnlySpan<string> tokens)
    {
        if (tokens.Length is < 1 or > 2) throw new Unsupported();
        if (tokens.Length == 1 && BclCompat.ReadAt(tokens,0) == "contain") return new(null, null, MaskFit.Contain);
        if (tokens.Length == 1 && BclCompat.ReadAt(tokens,0) == "cover") return new(null, null, MaskFit.Cover);
        return new(ParseDimension(BclCompat.ReadAt(tokens,0)), tokens.Length == 2 ? ParseDimension(BclCompat.ReadAt(tokens,1)) : null);

        static MaskLength? ParseDimension(string value)
        {
            return value == "auto" ? null : ParseMaskDimension(value);
        }
    }

    private static bool IsMaskPositionToken(string value) => MaskKeywordAxis(value) != MaskAxis.Neither || IsMaskLengthToken(value);

    private static MaskAxis MaskKeywordAxis(string value) => value switch
    {
        "left" or "right" => MaskAxis.Horizontal,
        "top" or "bottom" => MaskAxis.Vertical,
        "center" => MaskAxis.Either,
        _ => MaskAxis.Neither
    };

    private static MaskPosition ParseMaskPosition(ReadOnlySpan<string> tokens)
    {
        if (tokens.Length is < 1 or > 4) throw new Unsupported();
        if (tokens.Length == 1)
            return MaskKeywordAxis(BclCompat.ReadAt(tokens,0)) == MaskAxis.Vertical
                ? new(new(.5f, 0), MaskEdge(BclCompat.ReadAt(tokens,0), MaskAxis.Vertical))
                : new(MaskEdge(BclCompat.ReadAt(tokens,0), MaskAxis.Horizontal), new(.5f, 0));

        string first = BclCompat.ReadAt(tokens,0), second = BclCompat.ReadAt(tokens,1);
        if (tokens.Length == 2)
        {
            if (MaskKeywordAxis(first) != MaskAxis.Neither && MaskKeywordAxis(second) != MaskAxis.Neither &&
                (MaskKeywordAxis(first) == MaskAxis.Vertical || MaskKeywordAxis(second) == MaskAxis.Horizontal))
                (first, second) = (second, first);
            return new(MaskEdge(first, MaskAxis.Horizontal), MaskEdge(second, MaskAxis.Vertical));
        }

        int split = MaskKeywordAxis(second) == MaskAxis.Neither ? 2 : 1;
        second = BclCompat.ReadAt(tokens,split);
        var firstOffset = split == 2 ? ParseMaskLength(BclCompat.ReadAt(tokens,1)) : default;
        var secondOffset = split + 1 < tokens.Length ? ParseMaskLength(BclCompat.ReadAt(tokens,split + 1)) : default;
        if (tokens.Length - split > 2 || MaskKeywordAxis(first) == MaskAxis.Neither || MaskKeywordAxis(second) == MaskAxis.Neither ||
            split == 2 && first == "center" || split + 1 < tokens.Length && second == "center") throw new Unsupported();
        if (MaskKeywordAxis(first) == MaskAxis.Vertical || MaskKeywordAxis(second) == MaskAxis.Horizontal)
        {
            (first, second) = (second, first);
            (firstOffset, secondOffset) = (secondOffset, firstOffset);
        }
        return new(MaskEdge(first, MaskAxis.Horizontal, firstOffset), MaskEdge(second, MaskAxis.Vertical, secondOffset));
    }

    private static MaskLength MaskEdge(string value, MaskAxis axis, MaskLength offset = default)
    {
        var keywordAxis = MaskKeywordAxis(value);
        if (keywordAxis == MaskAxis.Neither) return ParseMaskLength(value);
        if (keywordAxis == MaskAxis.Either) return new(.5f, 0);
        if (keywordAxis != axis) throw new Unsupported();
        return value is "right" or "bottom" ? offset.FromEnd() : offset;
    }

    private static bool IsMaskLengthToken(string value) =>
        value[0] is >= '0' and <= '9' or '+' or '-' or '.' || IsMaskCalculation(value);

    private static MaskLength ParseMaskLength(string value) => ParseMaskMeasurement(value, MaskNumericUnit.Length, allowPercentage: true);

    private static MaskLength ParseMaskDimension(string value, bool allowPercentage = true)
    {
        var dimension = ParseMaskMeasurement(value, MaskNumericUnit.Length, allowPercentage);
        if (!IsMaskCalculation(value) && (dimension.Fraction < 0 || dimension.Offset < 0)) throw new Unsupported();
        return dimension;
    }
}
