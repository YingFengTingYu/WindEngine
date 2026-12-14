using V3 = System.Numerics.Vector3;

namespace WindEngine.Fonts.ColorGlyphs.Svg;

internal static partial class SvgColors
{
    // CSS Color 4 conversion matrices composed through XYZ. ProPhoto and CIE Lab
    // include Bradford adaptation between sRGB's D65 white and their D50 white.
    private static readonly MaskColorMatrix LinearSrgbToXyzD50 = new(
        new(.4360657469f, .3851515096f, .1430784200f),
        new(.2224931771f, .7168870131f, .0606198098f),
        new(.0139239215f, .0970813242f, .7140993568f));
    private static readonly MaskColorMatrix XyzD50ToLinearSrgb = new(
        new(3.134135853f, -1.617385998f, -.4906622179f),
        new(-.9787954766f, 1.916254377f, .0334428734f),
        new(.0719553926f, -.2289767598f, 1.405386035f));
    private static readonly MaskColorMatrix LinearSrgbToXyzD65 = new(
        new(.4123907993f, .3575843394f, .1804807884f),
        new(.2126390059f, .7151686788f, .0721923154f),
        new(.0193308187f, .1191947798f, .9505321522f));
    private static readonly MaskColorMatrix XyzD65ToLinearSrgb = new(
        new(3.240969942f, -1.537383178f, -.4986107603f),
        new(-.9692436363f, 1.875967502f, .0415550574f),
        new(.0556300797f, -.2039769589f, 1.056971514f));
    private static readonly MaskColorMatrix LinearSrgbToLinearP3 = new(
        new(.8224619687f, .1775380313f, 0),
        new(.0331941989f, .9668058011f, 0),
        new(.0170826307f, .0723974407f, .9105199286f));
    private static readonly MaskColorMatrix LinearP3ToLinearSrgb = new(
        new(1.224940176f, -.2249401763f, 0),
        new(-.0420569547f, 1.042056955f, 0),
        new(-.0196375546f, -.0786360456f, 1.098273600f));
    private static readonly MaskColorMatrix LinearSrgbToLinearA98 = new(
        new(.7151256069f, .2848743931f, 0),
        new(0, 1, 0),
        new(0, .0411619485f, .9588380515f));
    private static readonly MaskColorMatrix LinearA98ToLinearSrgb = new(
        new(1.398355744f, -.3983557440f, 0),
        new(0, 1, 0),
        new(0, -.0429289893f, 1.042928989f));
    private static readonly MaskColorMatrix LinearSrgbToLinearProPhoto = new(
        new(.5292769776f, .3301545020f, .1405685204f),
        new(.0983658595f, .8734707129f, .0281634276f),
        new(.0168753409f, .1176594143f, .8654652448f));
    private static readonly MaskColorMatrix LinearProPhotoToLinearSrgb = new(
        new(2.034380850f, -.7276357899f, -.3067450596f),
        new(-.2288257316f, 1.231742541f, -.0029168096f),
        new(-.0085588288f, -.1532667021f, 1.161825531f));
    private static readonly MaskColorMatrix LinearSrgbToLinearRec2020 = new(
        new(.6274038959f, .3292830384f, .0433130657f),
        new(.0690972894f, .9195403951f, .0113623156f),
        new(.0163914389f, .0880133079f, .8955952532f));
    private static readonly MaskColorMatrix LinearRec2020ToLinearSrgb = new(
        new(1.660491002f, -.5876411388f, -.0728498633f),
        new(-.1245504745f, 1.132899897f, -.0083494226f),
        new(-.0181507634f, -.1005788980f, 1.118729661f));

    private static readonly V3 D50White = new(.9642956764f, 1, .8251046025f);
    private const float CieLabEpsilon = 216f / 24389;
    private const float CieLabKappa = 24389f / 27;

    private static V3 ToCieLab(V3 linearSrgb)
    {
        var xyz = LinearSrgbToXyzD50.Apply(linearSrgb) / D50White;
        static float Lightness(float value) => value > CieLabEpsilon ? MathF.Cbrt(value) : (CieLabKappa * value + 16) / 116;
        float x = Lightness(xyz.X), y = Lightness(xyz.Y), z = Lightness(xyz.Z);
        return new(116 * y - 16, 500 * (x - y), 200 * (y - z));
    }

    private static V3 FromCieLab(V3 lab)
    {
        float y = (lab.X + 16) / 116;
        float x = y + lab.Y / 500, z = y - lab.Z / 200;
        static float InverseLightness(float value)
        {
            float cubed = value * value * value;
            return cubed > CieLabEpsilon ? cubed : (116 * value - 16) / CieLabKappa;
        }
        var xyz = new V3(InverseLightness(x), InverseLightness(y), InverseLightness(z)) * D50White;
        return XyzD50ToLinearSrgb.Apply(xyz);
    }

    private static V3 SignedPower(V3 color, float exponent)
    {
        float Channel(float value) => BclCompat.CopySign(MathF.Pow(MathF.Abs(value), exponent), value);
        return new(Channel(color.X), Channel(color.Y), Channel(color.Z));
    }

    private static V3 ProPhotoTransfer(V3 color, bool encode)
    {
        float threshold = encode ? 1f / 512 : 1f / 32;
        float slope = encode ? 16 : 1f / 16;
        float gamma = encode ? 1 / 1.8f : 1.8f;
        float Channel(float value) => MathF.Abs(value) <= threshold
            ? value * slope : BclCompat.CopySign(MathF.Pow(MathF.Abs(value), gamma), value);
        return new(Channel(color.X), Channel(color.Y), Channel(color.Z));
    }
}
