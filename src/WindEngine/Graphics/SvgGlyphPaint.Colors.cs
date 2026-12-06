using V3 = System.Numerics.Vector3;
using V4 = System.Numerics.Vector4;

namespace WindEngine;

internal sealed partial class SvgGlyphPaint
{
    private static V4 CssColor(string value, int function)
    {
        string name = value[..function].ToLowerInvariant();
        if (!value.EndsWith(')')) throw new Unsupported();

        string[] tokens = MaskTokens(value[(function + 1)..^1]).ToArray();
        bool legacy = tokens.Contains(",");
        bool predefined = name == "color";
        string first, second, third, alpha;
        if (legacy)
        {
            if (name is not ("rgb" or "rgba" or "hsl" or "hsla") ||
                tokens is not ([_, ",", _, ",", _] or [_, ",", _, ",", _, ",", _]))
                throw new Unsupported();
            (first, second, third) = (tokens[0], tokens[2], tokens[4]);
            alpha = tokens.Length == 7 ? tokens[6] : null;
        }
        else
        {
            ReadOnlySpan<string> channels = tokens;
            if (predefined)
            {
                if (channels.IsEmpty) throw new Unsupported();
                channels = channels[1..];
            }
            if (channels is not ([_, _, _] or [_, _, _, "/", _])) throw new Unsupported();
            (first, second, third) = (channels[0], channels[1], channels[2]);
            alpha = channels.Length == 5 ? channels[4] : null;
        }

        float Component(string token, float full = 1, bool percentageOnly = false, float percentScale = 1)
        {
            if (!legacy && token == "none") return 0;
            var parser = new MaskCalculationParser(token, MaskNumericUnit.Number);
            var number = parser.Read(IsMaskCalculation(token));
            if (number.Type == MaskNumericType.Of(MaskNumericUnit.Percentage))
                return MaskFloat(number.Resolve(0) * percentScale);
            if (!percentageOnly && number.Type == MaskNumericType.Of(MaskNumericUnit.Number))
                return MaskFloat(number.Resolve(0) / full);
            throw new Unsupported();
        }

        V3 rgb;
        switch (name)
        {
            case "rgb" or "rgba":
                rgb = new(Component(first, 255), Component(second, 255), Component(third, 255));
                break;
            case "hsl" or "hsla":
                rgb = FromHsl(new(Math.Clamp(Component(second, 100, legacy), 0, 1),
                    Math.Clamp(Component(third, 100, legacy), 0, 1), CssColorHue(first, !legacy)));
                break;
            case "hwb":
                rgb = FromHwb(new(Math.Clamp(Component(second, 100), 0, 1),
                    Math.Clamp(Component(third, 100), 0, 1), CssColorHue(first, true)));
                break;
            case "lab" or "oklab":
            {
                bool ok = name == "oklab";
                float lightness = ok ? 1 : 100, opponent = ok ? .4f : 125;
                V3 lab = new(Math.Clamp(Component(first, percentScale: lightness), 0, lightness),
                    Component(second, percentScale: opponent), Component(third, percentScale: opponent));
                rgb = FromMaskColorSpace(lab, ok ? MaskColorSpace.Oklab : MaskColorSpace.Lab);
                break;
            }
            case "lch" or "oklch":
            {
                bool ok = name == "oklch";
                float lightness = ok ? 1 : 100, chroma = ok ? .4f : 150;
                V3 lch = new(Math.Clamp(Component(first, percentScale: lightness), 0, lightness),
                    Math.Max(0, Component(second, percentScale: chroma)), CssColorHue(third, true));
                rgb = FromMaskColorSpace(lch, ok ? MaskColorSpace.Oklch : MaskColorSpace.Lch);
                break;
            }
            case "color":
                rgb = FromMaskColorSpace(new(Component(first), Component(second), Component(third)), CssPredefinedColorSpace(tokens[0]));
                break;
            default:
                throw new Unsupported();
        }
        if (!float.IsFinite(rgb.X) || !float.IsFinite(rgb.Y) || !float.IsFinite(rgb.Z)) throw new Unsupported();
        return new(V3.Clamp(rgb, V3.Zero, V3.One), alpha == null ? 1 : Math.Clamp(Component(alpha, 1), 0, 1));
    }

    private static MaskColorSpace CssPredefinedColorSpace(string name) => name switch
    {
        "srgb" => MaskColorSpace.Srgb,
        "srgb-linear" => MaskColorSpace.LinearSrgb,
        "display-p3" => MaskColorSpace.DisplayP3,
        "display-p3-linear" => MaskColorSpace.LinearDisplayP3,
        "a98-rgb" => MaskColorSpace.A98,
        "prophoto-rgb" => MaskColorSpace.ProPhoto,
        "rec2020" => MaskColorSpace.Rec2020,
        "xyz-d50" => MaskColorSpace.XyzD50,
        "xyz" or "xyz-d65" => MaskColorSpace.XyzD65,
        _ => throw new Unsupported()
    };

    private static float CssColorHue(string token, bool allowMissing)
    {
        if (allowMissing && token == "none") return 0;
        var parser = new MaskCalculationParser(token, MaskNumericUnit.Number);
        var number = parser.Read(IsMaskCalculation(token));
        double turns = number.Type == MaskNumericType.Of(MaskNumericUnit.Angle) ? number.Resolve(0)
            : number.Type == MaskNumericType.Of(MaskNumericUnit.Number) ? number.Resolve(0) / 360
            : throw new Unsupported();
        return MaskFloat(turns % 1);
    }
}
