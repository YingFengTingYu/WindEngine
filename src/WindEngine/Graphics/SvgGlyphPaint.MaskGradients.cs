using System.Globalization;
using V2 = System.Numerics.Vector2;
using V4 = System.Numerics.Vector4;

namespace WindEngine;

internal sealed partial class SvgGlyphPaint
{
    private readonly record struct MaskGradient(bool Repeating, string Arguments);
    private readonly record struct MaskGradientLine(Func<V2, float> Position, float Length);
    private readonly record struct MaskStopDefinition(MaskLength? Position, Func<V4, V4> Color);
    private readonly record struct MaskColorStop(float Position, Func<V4, V4> Color, float Exponent);

    private static MaskGradient ParseMaskGradient(string token)
    {
        int open = token.IndexOf('(');
        if (open < 0 || !token.EndsWith(')')) throw new Unsupported();
        bool repeating = token[..open].ToLowerInvariant() switch
        {
            "linear-gradient" => false,
            "repeating-linear-gradient" => true,
            _ => throw new Unsupported()
        };
        return new(repeating, token[(open + 1)..^1]);
    }

    private Func<V2, V4, V4> BuildMaskGradient(MaskGradient gradient, V2 size, string color)
    {
        var terms = ParseMaskLayers(gradient.Arguments, tokens => tokens);
        var first = terms[0][0];
        bool hasPrelude = first is "to" or "in" || IsMaskLengthToken(first);
        var prelude = hasPrelude ? terms[0] : [];
        bool linear = MaskGradientColorSpace(ref prelude);
        var line = LinearMaskGradient(size, prelude);
        var stops = MaskGradientStops(terms.AsSpan(hasPrelude ? 1 : 0), line.Length, color);
        if (stops.Length == 1) return (_, foreground) => Premultiply(stops[0].Color(foreground));

        float start = stops[0].Position;
        double period = (double)stops[^1].Position - start;
        if (gradient.Repeating && period == 0)
        {
            // CSS Images averages coincident repeating stops as if they were equally spaced.
            return (_, foreground) =>
            {
                var sum = (Premultiply(stops[0].Color(foreground)) + Premultiply(stops[^1].Color(foreground))) / 2;
                for (int i = 1; i < stops.Length - 1; i++) sum += Premultiply(stops[i].Color(foreground));
                return sum / (stops.Length - 1);
            };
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

    private MaskColorStop[] MaskGradientStops(ReadOnlySpan<string[]> terms, float length, string inheritedColor)
    {
        var definitions = new List<MaskStopDefinition>();
        foreach (var term in terms)
        {
            if (term.Length == 1 && IsMaskLengthToken(term[0]))
            {
                if (definitions.Count == 0 || definitions[^1].Color == null) throw new Unsupported();
                definitions.Add(new(ParseMaskLength(term[0]), null));
                continue;
            }
            if (term.Length > 3 || definitions.Count >= WorkLimit - 1) throw new Unsupported();
            var color = Solid(term[0], inheritedColor);
            definitions.Add(new(term.Length > 1 ? ParseMaskLength(term[1]) : null, color));
            if (term.Length == 3) definitions.Add(new(ParseMaskLength(term[2]), color));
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
