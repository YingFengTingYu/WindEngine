using WindEngine.Graphics.Drawing;
using WindEngine.Fonts.OpenType;
using V2 = System.Numerics.Vector2;
using V4 = System.Numerics.Vector4;
using V3 = System.Numerics.Vector3;

namespace WindEngine.Fonts.ColorGlyphs;

internal sealed partial class ColorGlyphPaint
{
    private readonly record struct Stop(float At, Func<Canvas, V4> Color);
    private Node Gradient(FontTable t, int format)
    {
        var line = Child(t, 1);
        int extend = line.U8(0);
        var stops = new Stop[line.U16(1)];
        for (int i = 0; i < stops.Length; i++)
        {
            int at = 3 + i * ((format & 1) == 0 ? 6 : 10);
            stops[i] = new(F2(line, at), Palette(line.U16(at + 2), F2(line, at + 4)));
        }
        V2 start = Point(t, 4);
        Func<V2, float> position;
        if (format <= 5)
        {
            var axis = Point(t, 8) - start;
            var tangent = Point(t, 12) - start;
            var normal = new V2(tangent.Y, -tangent.X);
            float length = V2.Dot(normal, axis);
            position = p => length == 0 ? float.NaN : V2.Dot(p - start, normal) / length;
        }
        else if (format <= 7)
        {
            position = RadialParameter(start, t.U16(8), Point(t, 10), t.U16(14));
        }
        else
        {
            float from = F2(t, 8) + 1, to = F2(t, 10) + 1;
            position = p =>
            {
                float a = MathF.Atan2(p.Y - start.Y, p.X - start.X) / MathF.PI;
                if (a < 0) a += 2;
                return (a - from) / (to - from);
            };
        }
        return new(Box.Infinite, (canvas, p) =>
        {
            float u = position(p);
            if (stops.Length == 0 || float.IsNaN(u)) return default;
            float first = stops[0].At, last = stops[^1].At, range = last - first;
            if (extend != 0 && range <= 0) return default;
            if (extend != 0 && (u < first || u > last))
            {
                float periods = (u - first) / range;
                float phase = periods - MathF.Floor(periods);
                if (extend == 2 && ((int)MathF.Floor(periods) & 1) != 0) phase = 1 - phase;
                u = first + range * phase;
            }
            int i = 0;
            while (i < stops.Length && stops[i].At <= u) i++;
            if (i == 0) return stops[0].Color(canvas);
            var left = stops[i - 1];
            if (i == stops.Length) return left.Color(canvas);
            return V4.Lerp(left.Color(canvas), stops[i].Color(canvas), (u - left.At) / (stops[i].At - left.At));
        });
    }

    internal static Func<V2, float> RadialParameter(V2 start, float r, V2 end, float endRadius)
    {
        var axis = end - start;
        float dr = endRadius - r, a = axis.LengthSquared() - dr * dr;
        return p =>
        {
            V2 v = p - start;
            float b = V2.Dot(v, axis) + r * dr, c = v.LengthSquared() - r * r;
            if (a == 0)
            {
                float u = c / (2 * b);
                return r + u * dr > 0 ? u : float.NaN;
            }
            float root = MathF.Sqrt(b * b - a * c);
            float lo = (b - root) / a, hi = (b + root) / a;
            if (lo > hi) (lo, hi) = (hi, lo);
            return r + hi * dr >= 0 ? hi : r + lo * dr >= 0 ? lo : float.NaN;
        };
    }

    private static readonly float[] Linear = Enumerable.Range(0, 256).Select(i =>
    {
        float s = i / 255f;
        return s <= .04045f ? s / 12.92f : MathF.Pow((s + .055f) / 1.055f, 2.4f);
    }).ToArray();
    private static byte Encode(float channel, float alpha)
    {
        if (alpha <= 0) return 0;
        float v = Math.Clamp(channel / alpha, 0, 1);
        float srgb = v <= .0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1 / 2.4f) - .055f;
        return (byte)Math.Clamp(MathF.Round(srgb * alpha * 255), 0, 255);
    }

    private static V4 Composite(V4 s, V4 d, int mode)
    {
        if (mode < 13) return mode switch
        {
            0 => default, 1 => s, 2 => d, 3 => Over(s, d), 4 => Over(d, s),
            5 => s * d.W, 6 => d * s.W, 7 => s * (1 - d.W), 8 => d * (1 - s.W),
            9 => s * d.W + d * (1 - s.W), 10 => d * s.W + s * (1 - d.W),
            11 => s * (1 - d.W) + d * (1 - s.W), _ => V4.Min(V4.One, s + d)
        };
        if (s.W == 0 || d.W == 0) return Over(s, d);
        V3 cs = new V3(s.X, s.Y, s.Z) / s.W, cb = new V3(d.X, d.Y, d.Z) / d.W;
        V3 blend = mode switch
        {
            24 => SetLum(SetSat(cs, Sat(cb)), Lum(cb)),
            25 => SetLum(SetSat(cb, Sat(cs)), Lum(cb)),
            26 => SetLum(cs, Lum(cb)), 27 => SetLum(cb, Lum(cs)),
            _ => new(Blend(cb.X, cs.X, mode), Blend(cb.Y, cs.Y, mode), Blend(cb.Z, cs.Z, mode))
        };
        return s * (1 - d.W) + d * (1 - s.W) + new V4(blend, 1) * (s.W * d.W);
    }

    private static float Blend(float b, float s, int mode) => mode switch
    {
        13 => b + s - b * s, 14 => HardLight(s, b), 15 => Math.Min(s,b), 16 => Math.Max(s,b),
        17 => b == 0 ? 0 : s == 1 ? 1 : Math.Min(1, b / (1 - s)),
        18 => b == 1 ? 1 : s == 0 ? 0 : 1 - Math.Min(1, (1 - b) / s),
        19 => HardLight(b,s),
        20 => s <= .5f ? b - (1 - 2*s)*b*(1-b) :
            b + (2*s-1)*((b <= .25f ? ((16*b-12)*b+4)*b : MathF.Sqrt(b))-b),
        21 => Math.Abs(b-s), 22 => b + s - 2*b*s, 23 => b*s,
        _ => throw new InvalidDataException("Unknown COLR composite mode.")
    };
    private static float HardLight(float b, float s) => s <= .5f ? 2*b*s : 1 - 2*(1-b)*(1-s);
    private static float Lum(V3 v) => V3.Dot(v, new(.3f, .59f, .11f));
    private static float Sat(V3 v) => Math.Max(v.X, Math.Max(v.Y, v.Z)) - Math.Min(v.X, Math.Min(v.Y, v.Z));
    private static V3 SetSat(V3 v, float sat)
    {
        float s = Sat(v);
        return s == 0 ? default : (v - new V3(Math.Min(v.X, Math.Min(v.Y, v.Z)))) * (sat / s);
    }
    private static V3 SetLum(V3 v, float l)
    {
        v += new V3(l - Lum(v));
        float min = Math.Min(v.X, Math.Min(v.Y, v.Z)), max = Math.Max(v.X, Math.Max(v.Y, v.Z));
        if (min < 0) v = new V3(l) + (v - new V3(l)) * (l / (l - min));
        if (max > 1) v = new V3(l) + (v - new V3(l)) * ((1 - l) / (max - l));
        return v;
    }
}
