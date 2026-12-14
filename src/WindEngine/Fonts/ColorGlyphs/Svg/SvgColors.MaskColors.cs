using V3 = System.Numerics.Vector3;
using V4 = System.Numerics.Vector4;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgSceneBuilder;

namespace WindEngine.Fonts.ColorGlyphs.Svg;

internal static partial class SvgColors
{
    internal enum MaskColorSpace { Srgb, LinearSrgb, Oklab, Oklch, Hsl, Hwb, Lab, Lch, DisplayP3, A98, ProPhoto, Rec2020, LinearDisplayP3, XyzD50, XyzD65 }
    internal enum MaskHue { Shorter, Longer, Increasing, Decreasing }
    internal readonly record struct MaskInterpolation(MaskColorSpace Space, MaskHue Hue, bool Explicit = false)
    {
        internal bool IsPolar => Space is MaskColorSpace.Oklch or MaskColorSpace.Hsl or MaskColorSpace.Hwb or MaskColorSpace.Lch;
    }

    internal readonly struct MaskGradientColor(CssPaintColor? value, MaskColorSpace space)
    {
        private readonly bool hasColor = value.HasValue;
        private readonly V4 rgb = value?.ToSrgb() ?? default;
        private readonly V4 coordinates = value?.InSpace(space) ?? default;
        internal V4 Resolve(V4 foreground) => hasColor ? rgb : foreground;
        internal V4 Coordinates(V4 foreground) => hasColor ? coordinates : new CssPaintColor(foreground).InSpace(space);
    }

    private readonly record struct MaskColorMatrix(V3 X, V3 Y, V3 Z)
    {
        internal V3 Apply(V3 channels) => new(V3.Dot(X, channels), V3.Dot(Y, channels), V3.Dot(Z, channels));
    }

    internal static MaskInterpolation ParseMaskColorInterpolation(ref string[] prelude)
    {
        int index = Array.IndexOf(prelude, "in");
        if (index < 0) return default;
        if (index + 1 >= prelude.Length) throw new Unsupported();

        var space = prelude[index + 1] switch
        {
            "oklab" => MaskColorSpace.Oklab,
            "oklch" => MaskColorSpace.Oklch,
            "hsl" => MaskColorSpace.Hsl,
            "hwb" => MaskColorSpace.Hwb,
            "lab" => MaskColorSpace.Lab,
            "lch" => MaskColorSpace.Lch,
            _ => CssPredefinedColorSpace(prelude[index + 1])
        };
        var interpolation = new MaskInterpolation(space, MaskHue.Shorter, Explicit: true);
        int end = index + 2;
        if (end < prelude.Length && prelude[end] is "shorter" or "longer" or "increasing" or "decreasing")
        {
            if (!interpolation.IsPolar || end + 1 >= prelude.Length || prelude[end + 1] != "hue") throw new Unsupported();
            interpolation = interpolation with { Hue = prelude[end] switch
            {
                "longer" => MaskHue.Longer,
                "increasing" => MaskHue.Increasing,
                "decreasing" => MaskHue.Decreasing,
                _ => MaskHue.Shorter
            } };
            end += 2;
        }
        prelude = [.. prelude.AsSpan(0, index), .. prelude.AsSpan(end)];
        return interpolation;
    }

    internal static V4 InterpolateMaskColor(MaskGradientColor left, MaskGradientColor right, V4 foreground, float t, MaskInterpolation interpolation)
    {
        var from = left.Coordinates(foreground);
        var to = right.Coordinates(foreground);
        float hue = interpolation.IsPolar ? InterpolateMaskHue(from.Z, to.Z, t, interpolation.Hue) : 0;
        for (int i = 0; i < 4; i++)
        {
            if (float.IsNaN(BclCompat.Component(from, i))) BclCompat.SetComponent(ref from, i, ZeroMissing(BclCompat.Component(to, i)));
            if (float.IsNaN(BclCompat.Component(to, i))) BclCompat.SetComponent(ref to, i, BclCompat.Component(from, i));
        }
        float alpha = BclCompat.Lerp(from.W, to.W, t);
        if (alpha == 0) return default;
        var mixed = V3.Lerp(RgbChannels(from) * from.W, RgbChannels(to) * to.W, t) / alpha;
        if (interpolation.IsPolar) mixed.Z = hue;
        // Keep the working space unbounded until conversion to the mask's sRGB channels.
        var rgb = V3.Clamp(FromMaskColorSpace(mixed, interpolation.Space), V3.Zero, V3.One);
        return new(rgb * alpha, alpha);
    }

    private static float InterpolateMaskHue(float first, float last, float t, MaskHue hue)
    {
        if (float.IsNaN(first)) first = last;
        if (float.IsNaN(last)) last = first;
        if (float.IsNaN(first)) return 0;
        float difference = last - first;
        difference += hue switch
        {
            MaskHue.Shorter when difference > .5f => -1,
            MaskHue.Shorter when difference < -.5f => 1,
            MaskHue.Longer when difference is > 0 and < .5f => -1,
            MaskHue.Longer when difference is > -.5f and <= 0 => 1,
            MaskHue.Increasing when difference < 0 => 1,
            MaskHue.Decreasing when difference > 0 => -1,
            _ => 0
        };
        return WrapHue(first + t * difference);
    }

    private static V3 RgbChannels(V4 value) => new(value.X, value.Y, value.Z);
    private static float WrapHue(float turns) => turns - MathF.Floor(turns);

    private enum CssChannel { Red, Green, Blue, Lightness, Colorfulness, Hue, OpponentA, OpponentB, Whiteness, Blackness }

    private static ReadOnlySpan<CssChannel> CssChannels(MaskColorSpace space) => space switch
    {
        MaskColorSpace.Lab or MaskColorSpace.Oklab => [CssChannel.Lightness, CssChannel.OpponentA, CssChannel.OpponentB],
        MaskColorSpace.Lch or MaskColorSpace.Oklch => [CssChannel.Lightness, CssChannel.Colorfulness, CssChannel.Hue],
        MaskColorSpace.Hsl => [CssChannel.Colorfulness, CssChannel.Lightness, CssChannel.Hue],
        MaskColorSpace.Hwb => [CssChannel.Whiteness, CssChannel.Blackness, CssChannel.Hue],
        _ => [CssChannel.Red, CssChannel.Green, CssChannel.Blue]
    };

    private static int ChannelIndex(ReadOnlySpan<CssChannel> channels, CssChannel channel)
    {
        for (int i = 0; i < channels.Length; i++)
            if (BclCompat.ReadAt(channels,i) == channel) return i;
        return -1;
    }

    private static void RestoreMissingChannels(ref V3 target, MaskColorSpace targetSpace, V3 source, MaskColorSpace sourceSpace)
    {
        var sourceChannels = CssChannels(sourceSpace);
        var targetChannels = CssChannels(targetSpace);
        // Unmatched coordinates form an analogous set. Carry the set only if every
        // source coordinate without an individual counterpart was missing.
        bool missingSet = true;
        for (int i = 0; i < 3; i++)
            if (ChannelIndex(targetChannels, BclCompat.ReadAt(sourceChannels,i)) < 0 && !float.IsNaN(BclCompat.Component(source, i))) missingSet = false;
        for (int i = 0; i < 3; i++)
        {
            int analogous = ChannelIndex(sourceChannels, BclCompat.ReadAt(targetChannels,i));
            if (analogous < 0 ? missingSet : float.IsNaN(BclCompat.Component(source, analogous))) BclCompat.SetComponent(ref target, i, float.NaN);
        }
    }

    private static V3 ToMaskColorSpace(V3 rgb, MaskColorSpace space) => space switch
    {
        MaskColorSpace.LinearSrgb => LinearRgb(rgb),
        MaskColorSpace.Oklab => ToOklab(LinearRgb(rgb)),
        MaskColorSpace.Oklch => ToPolarColor(ToOklab(LinearRgb(rgb)), .000004f),
        MaskColorSpace.Hsl or MaskColorSpace.Hwb => ToHslOrHwb(rgb, space),
        MaskColorSpace.Lab => ToCieLab(LinearRgb(rgb)),
        MaskColorSpace.Lch => ToPolarColor(ToCieLab(LinearRgb(rgb)), .0015f),
        MaskColorSpace.DisplayP3 => GammaRgb(LinearSrgbToLinearP3.Apply(LinearRgb(rgb))),
        MaskColorSpace.A98 => SignedPower(LinearSrgbToLinearA98.Apply(LinearRgb(rgb)), 256 / 563f),
        MaskColorSpace.ProPhoto => ProPhotoTransfer(LinearSrgbToLinearProPhoto.Apply(LinearRgb(rgb)), encode: true),
        MaskColorSpace.Rec2020 => SignedPower(LinearSrgbToLinearRec2020.Apply(LinearRgb(rgb)), 1 / 2.4f),
        MaskColorSpace.LinearDisplayP3 => LinearSrgbToLinearP3.Apply(LinearRgb(rgb)),
        MaskColorSpace.XyzD50 => LinearSrgbToXyzD50.Apply(LinearRgb(rgb)),
        MaskColorSpace.XyzD65 => LinearSrgbToXyzD65.Apply(LinearRgb(rgb)),
        _ => rgb
    };

    private static V3 FromMaskColorSpace(V3 color, MaskColorSpace space) => space switch
    {
        MaskColorSpace.LinearSrgb => GammaRgb(color),
        MaskColorSpace.Oklab => GammaRgb(FromOklab(color)),
        MaskColorSpace.Oklch => GammaRgb(FromOklab(FromPolarColor(color))),
        MaskColorSpace.Hsl => FromHsl(color),
        MaskColorSpace.Hwb => FromHwb(color),
        MaskColorSpace.Lab => GammaRgb(FromCieLab(color)),
        MaskColorSpace.Lch => GammaRgb(FromCieLab(FromPolarColor(color))),
        MaskColorSpace.DisplayP3 => GammaRgb(LinearP3ToLinearSrgb.Apply(LinearRgb(color))),
        MaskColorSpace.A98 => GammaRgb(LinearA98ToLinearSrgb.Apply(SignedPower(color, 563 / 256f))),
        MaskColorSpace.ProPhoto => GammaRgb(LinearProPhotoToLinearSrgb.Apply(ProPhotoTransfer(color, encode: false))),
        MaskColorSpace.Rec2020 => GammaRgb(LinearRec2020ToLinearSrgb.Apply(SignedPower(color, 2.4f))),
        MaskColorSpace.LinearDisplayP3 => GammaRgb(LinearP3ToLinearSrgb.Apply(color)),
        MaskColorSpace.XyzD50 => GammaRgb(XyzD50ToLinearSrgb.Apply(color)),
        MaskColorSpace.XyzD65 => GammaRgb(XyzD65ToLinearSrgb.Apply(color)),
        _ => color
    };

    private static V3 LinearRgb(V3 rgb) => new(LinearRgbChannel(rgb.X), LinearRgbChannel(rgb.Y), LinearRgbChannel(rgb.Z));
    private static V3 GammaRgb(V3 linear) => new(GammaRgbChannel(linear.X), GammaRgbChannel(linear.Y), GammaRgbChannel(linear.Z));
    private static float LinearRgbChannel(float value) => BclCompat.CopySign(LinearChannel(MathF.Abs(value)), value);
    private static float GammaRgbChannel(float value) => BclCompat.CopySign(Srgb(MathF.Abs(value)), value);

    // Oklab's LMS matrices composed with the linear sRGB basis.
    private static readonly MaskColorMatrix LinearRgbToOklabLms = new(
        new(.4122214708f, .5363325363f, .0514459929f),
        new(.2119034982f, .6806995451f, .1073969566f),
        new(.0883024619f, .2817188376f, .6299787005f));
    private static readonly MaskColorMatrix OklabLmsToOklab = new(
        new(.2104542553f, .7936177850f, -.0040720468f),
        new(1.9779984951f, -2.4285922050f, .4505937099f),
        new(.0259040371f, .7827717662f, -.8086757660f));
    private static readonly MaskColorMatrix OklabToOklabLms = new(
        new(1, .3963377774f, .2158037573f),
        new(1, -.1055613458f, -.0638541728f),
        new(1, -.0894841775f, -1.2914855480f));
    private static readonly MaskColorMatrix OklabLmsToLinearRgb = new(
        new(4.0767416621f, -3.3077115913f, .2309699292f),
        new(-1.2684380046f, 2.6097574011f, -.3413193965f),
        new(-.0041960863f, -.7034186147f, 1.7076147010f));

    private static V3 ToOklab(V3 linear)
    {
        var lms = LinearRgbToOklabLms.Apply(linear);
        return OklabLmsToOklab.Apply(new(MathF.Cbrt(lms.X), MathF.Cbrt(lms.Y), MathF.Cbrt(lms.Z)));
    }

    private static V3 FromOklab(V3 lab)
    {
        var lms = OklabToOklabLms.Apply(lab);
        return OklabLmsToLinearRgb.Apply(lms * lms * lms);
    }

    private static V3 ToPolarColor(V3 linear, float powerlessChroma)
    {
        float chroma = MathF.Sqrt(linear.Y * linear.Y + linear.Z * linear.Z);
        if (chroma <= powerlessChroma) return new(linear.X, 0, float.NaN);
        return new(linear.X, chroma, WrapHue(MathF.Atan2(linear.Z, linear.Y) / BclCompat.TauF));
    }

    private static V3 FromPolarColor(V3 polar)
    {
        var (sin, cos) = BclCompat.SinCos(polar.Z * BclCompat.TauF);
        return new(polar.X, polar.Y * cos, polar.Y * sin);
    }

    // Polar colors store hue last. HSL stores saturation and lightness, HWB stores whiteness and blackness.
    private static V3 ToHslOrHwb(V3 rgb, MaskColorSpace space)
    {
        float max = Math.Max(rgb.X, Math.Max(rgb.Y, rgb.Z));
        float min = Math.Min(rgb.X, Math.Min(rgb.Y, rgb.Z));
        float chroma = max - min;
        float hue = float.NaN;
        if (chroma > 0)
        {
            float sector = max == rgb.X ? (rgb.Y - rgb.Z) / chroma :
                max == rgb.Y ? 2 + (rgb.Z - rgb.X) / chroma : 4 + (rgb.X - rgb.Y) / chroma;
            hue = WrapHue(sector / 6);
        }
        if (space == MaskColorSpace.Hwb) return new(min, 1 - max, hue);
        float lightness = (max + min) / 2;
        const float powerless = .00001f;
        float saturation = chroma == 0 || MathF.Abs(lightness) <= powerless || MathF.Abs(1 - lightness) < powerless
            ? 0 : (max - lightness) / Math.Min(lightness, 1 - lightness);
        if (saturation < 0)
        {
            saturation = -saturation;
            hue = WrapHue(hue + .5f);
        }
        if (saturation <= powerless) return new(0, lightness, float.NaN);
        return new(saturation, lightness, hue);
    }

    private static V3 FromHsl(V3 color)
    {
        float chroma = (1 - MathF.Abs(2 * color.Y - 1)) * color.X;
        return HueChannels(color.Z) * chroma + new V3(color.Y - chroma / 2);
    }

    private static V3 FromHwb(V3 color)
    {
        float gray = color.X + color.Y;
        return gray >= 1 ? new(color.X / gray) : HueChannels(color.Z) * (1 - gray) + new V3(color.X);
    }

    private static V3 HueChannels(float hue)
    {
        float Channel(float phase) => Math.Clamp(MathF.Abs(WrapHue(hue + phase) * 6 - 3) - 1, 0, 1);
        return new(Channel(0), Channel(2f / 3), Channel(1f / 3));
    }
}
