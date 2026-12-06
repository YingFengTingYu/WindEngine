using System.Globalization;
using V2 = System.Numerics.Vector2;
using V4 = System.Numerics.Vector4;

namespace WindEngine;

internal sealed partial class SvgGlyphPaint
{
    private enum MaskGradientKind { Linear, Radial, Conic }
    private enum RadialExtent { FarthestCorner, FarthestSide, ClosestSide, ClosestCorner }
    private readonly record struct MaskGradient(MaskGradientKind Kind, bool Repeating, string Arguments);
    private readonly record struct MaskGradientLine(Func<V2, float> Position, float Length, bool Collapsed = false);
    private readonly record struct MaskStopDefinition(MaskLength? Position, Func<V4, V4> Color);
    private readonly record struct MaskColorStop(float Position, Func<V4, V4> Color, float Exponent);

    private static MaskGradient ParseMaskGradient(string token)
    {
        int open = token.IndexOf('(');
        if (open < 0 || !token.EndsWith(')')) throw new Unsupported();
        var name = token[..open].ToLowerInvariant();
        const string repeatingPrefix = "repeating-";
        bool repeating = name.StartsWith(repeatingPrefix, StringComparison.Ordinal);
        var kind = (repeating ? name[repeatingPrefix.Length..] : name) switch
        {
            "linear-gradient" => MaskGradientKind.Linear,
            "radial-gradient" => MaskGradientKind.Radial,
            "conic-gradient" => MaskGradientKind.Conic,
            _ => throw new Unsupported()
        };
        return new(kind, repeating, token[(open + 1)..^1]);
    }

    private Func<V2, V4, V4> BuildMaskGradient(MaskGradient gradient, V2 size, string color)
    {
        var terms = ParseMaskLayers(gradient.Arguments, tokens => tokens);
        var first = terms[0][0];
        bool hasPrelude = first == "in" || gradient.Kind switch
        {
            MaskGradientKind.Linear => first == "to" || IsMaskLengthToken(first),
            MaskGradientKind.Radial => first is "at" or "circle" or "ellipse" or "closest-side" or "closest-corner" or
                "farthest-side" or "farthest-corner" || IsMaskLengthToken(first),
            _ => first is "from" or "at"
        };
        var prelude = hasPrelude ? terms[0] : [];
        bool linear = MaskGradientColorSpace(ref prelude);
        var line = gradient.Kind switch
        {
            MaskGradientKind.Linear => LinearMaskGradient(size, prelude),
            MaskGradientKind.Radial => RadialMaskGradient(size, prelude),
            _ => ConicMaskGradient(size, prelude)
        };
        var stops = MaskGradientStops(terms.AsSpan(hasPrelude ? 1 : 0), line.Length, color, gradient.Kind == MaskGradientKind.Conic);
        if (stops.Length == 1) return (_, foreground) => Premultiply(stops[0].Color(foreground));

        float start = stops[0].Position;
        double period = (double)stops[^1].Position - start;
        if (line.Collapsed || gradient.Repeating && period == 0)
        {
            if (!gradient.Repeating) return (_, foreground) => Premultiply(stops[^1].Color(foreground));
            // Only currentColor can depend on the caller's foreground. Isolate its contribution
            // so a solid result does not traverse the stop list on every pixel sample.
            var constant = AverageMaskGradient(stops, period, V4.Zero);
            float foregroundWeight = AverageMaskGradient(stops, period, V4.One).W - constant.W;
            return (_, foreground) => constant + Premultiply(foreground) * foregroundWeight;
        }

        return (point, foreground) =>
        {
            var position = line.Position(point);
            if (gradient.Repeating)
            {
                double offset = ((double)position - start) % period;
                position = start + (float)(offset < 0 ? offset + period : offset);
            }
            return SampleMaskGradient(stops, position, foreground, linear);
        };
    }

    private static V4 AverageMaskGradient(MaskColorStop[] stops, double period, V4 foreground)
    {
        V4 sum = default;
        var previous = Premultiply(stops[0].Color(foreground));
        for (int i = 1; i < stops.Length; i++)
        {
            // When repeating stops coincide, CSS Images averages them as if equally spaced.
            float weight = period == 0 ? 1f / (stops.Length - 1) : (float)(((double)stops[i].Position - stops[i - 1].Position) / period);
            var color = Premultiply(stops[i].Color(foreground));
            sum += (previous + color) * (weight / 2);
            previous = color;
        }
        return sum;
    }

    private static bool MaskGradientColorSpace(ref string[] prelude)
    {
        int index = Array.IndexOf(prelude, "in");
        if (index < 0) return false;
        if (index + 1 >= prelude.Length) throw new Unsupported();
        bool linear = prelude[index + 1] switch
        {
            "srgb" => false,
            "srgb-linear" => true,
            _ => throw new Unsupported()
        };
        prelude = [.. prelude.AsSpan(0, index), .. prelude.AsSpan(index + 2)];
        return linear;
    }

    private static MaskGradientLine LinearMaskGradient(V2 size, ReadOnlySpan<string> prelude)
    {
        V2 direction = V2.UnitY;
        if (prelude.Length == 1)
        {
            var (sin, cos) = MathF.SinCos((ReadMaskAngle(prelude[0]) % 1) * MathF.Tau);
            direction = new(sin, -cos);
        }
        else if (prelude.Length != 0)
        {
            if (prelude.Length > 3 || prelude[0] != "to") throw new Unsupported();
            direction = GradientSide(prelude[1]);
            if (prelude.Length == 3)
            {
                var other = GradientSide(prelude[2]);
                if (V2.Dot(direction, other) != 0) throw new Unsupported();
                // A corner-to-corner gradient line is perpendicular to the other diagonal.
                direction = V2.Normalize((direction + other) * new V2(size.Y, size.X));
            }
        }

        float length = V2.Dot(V2.Abs(direction), size);
        var center = size / 2;
        return new(point => V2.Dot(point - center, direction) + length / 2, length);
    }

    private static V2 GradientSide(string token) => token switch
    {
        "left" => -V2.UnitX,
        "right" => V2.UnitX,
        "top" => -V2.UnitY,
        "bottom" => V2.UnitY,
        _ => throw new Unsupported()
    };

    private static MaskGradientLine RadialMaskGradient(V2 size, ReadOnlySpan<string> prelude)
    {
        var center = GradientCenter(size, ref prelude);
        RadialExtent? extent = null;
        bool? circle = null;
        Span<MaskLength> dimensions = stackalloc MaskLength[2];
        int count = 0;
        bool containsPercent = false;
        foreach (string token in prelude)
        {
            if (token is "circle" or "ellipse")
            {
                if (circle.HasValue) throw new Unsupported();
                circle = token == "circle";
            }
            else if (IsMaskLengthToken(token))
            {
                if (count == dimensions.Length || extent.HasValue) throw new Unsupported();
                var dimension = ParseMaskLength(token);
                if (dimension.Fraction < 0 || dimension.Pixels < 0) throw new Unsupported();
                dimensions[count++] = dimension;
                containsPercent |= token.EndsWith('%');
            }
            else
            {
                if (extent.HasValue || count != 0) throw new Unsupported();
                extent = token switch
                {
                    "closest-side" => RadialExtent.ClosestSide,
                    "farthest-side" => RadialExtent.FarthestSide,
                    "closest-corner" => RadialExtent.ClosestCorner,
                    "farthest-corner" => RadialExtent.FarthestCorner,
                    _ => throw new Unsupported()
                };
            }
        }

        bool circular = circle ?? count == 1;
        V2 radius;
        if (count == 0) radius = RadialGradientRadius(size, center, circular, extent ?? RadialExtent.FarthestCorner);
        else if (circular && count == 1 && !containsPercent) radius = new(dimensions[0].Pixels);
        else if (!circular && count == 2) radius = new(dimensions[0].Resolve(size.X), dimensions[1].Resolve(size.Y));
        else throw new Unsupported();
        if (!float.IsFinite(radius.X) || !float.IsFinite(radius.Y)) throw new Unsupported();

        if (circular) return new(point => (point - center).Length(), radius.X);
        if (radius.X == 0) return new(point => MathF.Abs(point.X - center.X), 0);
        if (radius.Y == 0) return new(null, radius.X, Collapsed: true);
        double verticalScale = (double)radius.X / radius.Y;
        return new(point =>
        {
            double x = (double)point.X - center.X, y = ((double)point.Y - center.Y) * verticalScale;
            return (float)Math.Sqrt(x * x + y * y);
        }, radius.X);
    }

    private static V2 RadialGradientRadius(V2 size, V2 center, bool circular, RadialExtent extent)
    {
        bool closest = extent is RadialExtent.ClosestSide or RadialExtent.ClosestCorner;
        bool corner = extent is RadialExtent.ClosestCorner or RadialExtent.FarthestCorner;
        var distances = closest ? V2.Min(V2.Abs(center), V2.Abs(size - center)) : V2.Max(V2.Abs(center), V2.Abs(size - center));
        if (!circular) return corner ? distances * MathF.Sqrt(2) : distances;
        return new(corner ? distances.Length() : closest ? Math.Min(distances.X, distances.Y) : Math.Max(distances.X, distances.Y));
    }

    private static MaskGradientLine ConicMaskGradient(V2 size, ReadOnlySpan<string> prelude)
    {
        var center = GradientCenter(size, ref prelude);
        float from = 0;
        if (prelude.Length != 0)
        {
            if (prelude.Length != 2 || prelude[0] != "from") throw new Unsupported();
            from = ReadMaskAngle(prelude[1]) % 1;
        }
        return new(point =>
        {
            var delta = point - center;
            float angle = MathF.Atan2(delta.X, -delta.Y) / MathF.Tau - from;
            return angle - MathF.Floor(angle);
        }, 1);
    }

    private static V2 GradientCenter(V2 size, ref ReadOnlySpan<string> prelude)
    {
        int at = prelude.IndexOf("at");
        if (at < 0) return size / 2;
        if (prelude.Length - at == 4) throw new Unsupported();
        var position = ParseMaskPosition(prelude[(at + 1)..]);
        prelude = prelude[..at];
        var center = new V2(position.X.Resolve(size.X), position.Y.Resolve(size.Y));
        if (!float.IsFinite(center.X) || !float.IsFinite(center.Y)) throw new Unsupported();
        return center;
    }

    private static float ReadMaskAngle(string value)
    {
        int end = value.Length;
        while (end > 0 && char.IsAsciiLetter(value[end - 1])) end--;
        if (!float.TryParse(value.AsSpan(0, end), NumberStyles.Float, CultureInfo.InvariantCulture, out float number) ||
            !float.IsFinite(number)) throw new Unsupported();
        return value[end..] switch
        {
            "" when number == 0 => 0,
            "deg" => number / 360,
            "grad" => number / 400,
            "rad" => number / MathF.Tau,
            "turn" => number,
            _ => throw new Unsupported()
        };
    }

    private MaskColorStop[] MaskGradientStops(ReadOnlySpan<string[]> terms, float length, string inheritedColor, bool angular)
    {
        MaskLength ReadPosition(string token) => angular && !token.EndsWith('%') ? new(0, ReadMaskAngle(token)) : ParseMaskLength(token);
        var definitions = new List<MaskStopDefinition>();
        foreach (var term in terms)
        {
            if (term.Length == 1 && IsMaskLengthToken(term[0]))
            {
                if (definitions.Count == 0 || definitions[^1].Color == null) throw new Unsupported();
                definitions.Add(new(ReadPosition(term[0]), null));
                continue;
            }
            if (term.Length > 3 || definitions.Count >= WorkLimit - 1) throw new Unsupported();
            var color = Solid(term[0], inheritedColor);
            definitions.Add(new(term.Length > 1 ? ReadPosition(term[1]) : null, color));
            if (term.Length == 3) definitions.Add(new(ReadPosition(term[2]), color));
        }
        if (definitions.Count == 0 || definitions[^1].Color == null) throw new Unsupported();

        // Resolve specified positions first, then distribute each run of omitted positions.
        var positions = new float[definitions.Count];
        positions[0] = definitions[0].Position?.Resolve(length) ?? 0;
        if (!float.IsFinite(positions[0])) throw new Unsupported();
        int previous = 0;
        for (int i = 1; i < positions.Length; i++)
        {
            float? position = definitions[i].Position?.Resolve(length);
            if (position == null && i != positions.Length - 1) continue;
            float current = Math.Max(positions[previous], position ?? length);
            if (!float.IsFinite(current)) throw new Unsupported();
            for (int j = previous + 1; j < i; j++)
                positions[j] = float.Lerp(positions[previous], current, (j - previous) / (float)(i - previous));
            positions[i] = current;
            previous = i;
        }

        var stops = new List<MaskColorStop>();
        float? hint = null;
        for (int i = 0; i < positions.Length; i++)
        {
            var definition = definitions[i];
            float position = positions[i];
            if (definition.Color == null)
            {
                hint = position;
                continue;
            }
            float exponent = 1;
            if (hint.HasValue && position > stops[^1].Position)
            {
                float midpoint = (hint.Value - stops[^1].Position) / (position - stops[^1].Position);
                exponent = midpoint >= 1 ? float.PositiveInfinity : -1 / MathF.Log2(midpoint);
            }
            stops.Add(new(position, definition.Color, exponent));
            hint = null;
        }
        return stops.ToArray();
    }

    private static V4 SampleMaskGradient(MaskColorStop[] stops, float position, V4 foreground, bool linear)
    {
        int low = 0, high = stops.Length;
        while (low < high)
        {
            int mid = (low + high) / 2;
            if (stops[mid].Position <= position) low = mid + 1;
            else high = mid;
        }
        if (low == 0) return Premultiply(stops[0].Color(foreground));
        var left = stops[low - 1];
        if (low == stops.Length || position == left.Position) return Premultiply(left.Color(foreground));
        var right = stops[low];
        float u = (position - left.Position) / (right.Position - left.Position);
        if (right.Exponent != 1) u = MathF.Pow(u, right.Exponent);
        var a = left.Color(foreground);
        var b = right.Color(foreground);
        if (!linear) return V4.Lerp(Premultiply(a), Premultiply(b), u);

        a = Premultiply(new V4(LinearChannel(a.X), LinearChannel(a.Y), LinearChannel(a.Z), a.W));
        b = Premultiply(new V4(LinearChannel(b.X), LinearChannel(b.Y), LinearChannel(b.Z), b.W));
        var result = V4.Lerp(a, b, u);
        if (result.W == 0) return default;
        var straight = result / result.W;
        return Premultiply(new V4(Srgb(straight.X), Srgb(straight.Y), Srgb(straight.Z), result.W));
    }
}
