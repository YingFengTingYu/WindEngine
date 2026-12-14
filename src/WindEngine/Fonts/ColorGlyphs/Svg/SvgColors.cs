using V3 = System.Numerics.Vector3;
using V4 = System.Numerics.Vector4;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgMaskMath;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgMasks;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgSceneBuilder;

namespace WindEngine.Fonts.ColorGlyphs.Svg;

internal static partial class SvgColors
{
    internal readonly record struct CssPaintColor(V4 Components, MaskColorSpace Space = MaskColorSpace.Srgb, bool ColorFunction = false)
    {
        internal bool UsesOklabByDefault => ColorFunction || Space is MaskColorSpace.Lab or MaskColorSpace.Lch or
            MaskColorSpace.Oklab or MaskColorSpace.Oklch || HasMissingChannels(RgbChannels(Components)) || float.IsNaN(Components.W);

        internal V4 ToSrgb()
        {
            var rgb = FromMaskColorSpace(ZeroMissingChannels(RgbChannels(Components)), Space);
            if (!float.IsFinite(rgb.X) || !float.IsFinite(rgb.Y) || !float.IsFinite(rgb.Z)) throw new Unsupported();
            return new(V3.Clamp(rgb, V3.Zero, V3.One), ZeroMissing(Components.W));
        }

        internal V4 InSpace(MaskColorSpace space)
        {
            if (Space == space) return Components;
            var source = RgbChannels(Components);
            var rgb = FromMaskColorSpace(ZeroMissingChannels(source), Space);
            var converted = ToMaskColorSpace(rgb, space);
            if (HasMissingChannels(source)) RestoreMissingChannels(ref converted, space, source, Space);
            return new(converted, Components.W);
        }
    }

    private static float ZeroMissing(float value) => float.IsNaN(value) ? 0 : value;
    private static V3 ZeroMissingChannels(V3 value) => new(ZeroMissing(value.X), ZeroMissing(value.Y), ZeroMissing(value.Z));
    private static bool HasMissingChannels(V3 value) => float.IsNaN(value.X) || float.IsNaN(value.Y) || float.IsNaN(value.Z);

    internal static CssPaintColor CssColor(string value, int function)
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
            if (channels.Length != 3 && (channels.Length != 5 || BclCompat.ReadAt(channels, 3) != "/")) throw new Unsupported();
            (first, second, third) = (BclCompat.ReadAt(channels,0), BclCompat.ReadAt(channels,1), BclCompat.ReadAt(channels,2));
            alpha = channels.Length == 5 ? BclCompat.ReadAt(channels,4) : null;
        }

        float Component(string token, float full = 1, bool percentageOnly = false, float percentScale = 1)
        {
            if (!legacy && token == "none") return float.NaN;
            var parser = new MaskCalculationParser(token, MaskNumericUnit.Number);
            var number = parser.Read(IsMaskCalculation(token));
            if (number.Type == MaskNumericType.Of(MaskNumericUnit.Percentage))
                return MaskFloat(number.Resolve(0) * percentScale);
            if (!percentageOnly && number.Type == MaskNumericType.Of(MaskNumericUnit.Number))
                return MaskFloat(number.Resolve(0) / full);
            throw new Unsupported();
        }

        V3 coordinates;
        MaskColorSpace space;
        switch (name)
        {
            case "rgb" or "rgba":
                space = MaskColorSpace.Srgb;
                coordinates = new(Math.Clamp(Component(first, 255), 0, 1), Math.Clamp(Component(second, 255), 0, 1),
                    Math.Clamp(Component(third, 255), 0, 1));
                break;
            case "hsl" or "hsla":
                space = MaskColorSpace.Hsl;
                coordinates = new(Math.Clamp(Component(second, 100, legacy), 0, 1),
                    Math.Clamp(Component(third, 100, legacy), 0, 1), CssColorHue(first, !legacy));
                break;
            case "hwb":
                space = MaskColorSpace.Hwb;
                coordinates = new(Math.Clamp(Component(second, 100), 0, 1),
                    Math.Clamp(Component(third, 100), 0, 1), CssColorHue(first, true));
                break;
            case "lab" or "oklab":
            {
                bool ok = name == "oklab";
                float lightness = ok ? 1 : 100, opponent = ok ? .4f : 125;
                space = ok ? MaskColorSpace.Oklab : MaskColorSpace.Lab;
                coordinates = new(Math.Clamp(Component(first, percentScale: lightness), 0, lightness),
                    Component(second, percentScale: opponent), Component(third, percentScale: opponent));
                break;
            }
            case "lch" or "oklch":
            {
                bool ok = name == "oklch";
                float lightness = ok ? 1 : 100, chroma = ok ? .4f : 150;
                space = ok ? MaskColorSpace.Oklch : MaskColorSpace.Lch;
                coordinates = new(Math.Clamp(Component(first, percentScale: lightness), 0, lightness),
                    Math.Max(0, Component(second, percentScale: chroma)), CssColorHue(third, true));
                break;
            }
            case "color":
                space = CssPredefinedColorSpace(tokens[0]);
                coordinates = new(Component(first), Component(second), Component(third));
                break;
            default:
                throw new Unsupported();
        }
        return new(new(coordinates, alpha == null ? 1 : Math.Clamp(Component(alpha), 0, 1)), space, predefined);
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
        if (allowMissing && token == "none") return float.NaN;
        var parser = new MaskCalculationParser(token, MaskNumericUnit.Number);
        var number = parser.Read(IsMaskCalculation(token));
        double turns = number.Type == MaskNumericType.Of(MaskNumericUnit.Angle) ? number.Resolve(0)
            : number.Type == MaskNumericType.Of(MaskNumericUnit.Number) ? number.Resolve(0) / 360
            : throw new Unsupported();
        return WrapHue(MaskFloat(turns % 1));
    }
}
