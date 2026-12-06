using V3 = System.Numerics.Vector3;
using V4 = System.Numerics.Vector4;

namespace WindEngine;

internal sealed partial class SvgGlyphPaint
{
    private static V4 CssColor(string value, int function)
    {
        string name = value[..function].ToLowerInvariant();
        if (name is not ("rgb" or "rgba" or "hsl" or "hsla" or "hwb") || !value.EndsWith(')')) throw new Unsupported();

        string[] tokens = MaskTokens(value[(function + 1)..^1]).ToArray();
        bool legacy = tokens.Contains(",");
        string first, second, third, alpha;
        if (legacy)
        {
            if (name == "hwb" || tokens is not ([_, ",", _, ",", _] or [_, ",", _, ",", _, ",", _]))
                throw new Unsupported();
            (first, second, third) = (tokens[0], tokens[2], tokens[4]);
            alpha = tokens.Length == 7 ? tokens[6] : null;
        }
        else
        {
            if (tokens is not ([_, _, _] or [_, _, _, "/", _])) throw new Unsupported();
            (first, second, third) = (tokens[0], tokens[1], tokens[2]);
            alpha = tokens.Length == 5 ? tokens[4] : null;
        }

        float Component(string token, float full, bool percentageOnly = false)
        {
            if (!legacy && token == "none") return 0;
            var parser = new MaskCalculationParser(token, MaskNumericUnit.Number);
            var number = parser.Read(IsMaskCalculation(token));
            if (number.Type == MaskNumericType.Of(MaskNumericUnit.Percentage))
                return MaskFloat(number.Resolve(0));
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
            default:
                rgb = FromHwb(new(Math.Clamp(Component(second, 100), 0, 1),
                    Math.Clamp(Component(third, 100), 0, 1), CssColorHue(first, true)));
                break;
        }
        return new(V3.Clamp(rgb, V3.Zero, V3.One), alpha == null ? 1 : Math.Clamp(Component(alpha, 1), 0, 1));
    }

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
