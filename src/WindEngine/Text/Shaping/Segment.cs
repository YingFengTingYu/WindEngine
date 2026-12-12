using WindEngine.Fonts;
using WindEngine.Text.Shaping.OpenType;

namespace WindEngine.Text.Shaping;

internal readonly record struct ScriptOptions(FontFeatureSettings Features, string Language);

internal sealed record Segment(int Level, int Face, string Script, List<ShapedGlyph> Glyphs)
{
    internal Dictionary<int, (int Start, int End)> Reordered { get; set; }
    internal List<PresentationRequest> Requests { get; set; }
}

internal readonly record struct PresentationRequest(int Start, bool TextOnly) : IComparable<PresentationRequest>
{
    public int CompareTo(PresentationRequest other) => Start.CompareTo(other.Start);
}
