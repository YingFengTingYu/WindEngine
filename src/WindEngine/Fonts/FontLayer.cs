using WindEngine.Text.Shaping;

namespace WindEngine.Fonts
{
    internal readonly record struct FontLayer(ResolvedFontLayer Style, ShapingRun Run);
}
