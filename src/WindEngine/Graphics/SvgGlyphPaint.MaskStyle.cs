using System.Xml.Linq;

namespace WindEngine;

internal sealed partial class SvgGlyphPaint
{
    private enum MaskMode { MatchSource, Alpha, Luminance }
    private enum MaskComposite { Add, Subtract, Intersect, Exclude }
    private readonly record struct MaskDeclaration(string Value, int Rank);
    private readonly record struct MaskStyle(string[] Sources, MaskMode[] Modes, MaskComposite[] Composites, bool LegacyReference);

    private static MaskStyle? ReadMaskStyle(XElement element)
    {
        var shorthand = new MaskDeclaration((string)element.Attribute("mask"), 0);
        var images = new MaskDeclaration((string)element.Attribute("mask-image"), 1);
        var modes = new MaskDeclaration((string)element.Attribute("mask-mode"), 1);
        var composites = new MaskDeclaration((string)element.Attribute("mask-composite"), 1);

        if ((string)element.Attribute("style") is { } style)
            foreach (var declaration in style.Split(';'))
            {
                int colon = declaration.IndexOf(':');
                if (colon <= 0) continue;
                var name = declaration[..colon].Trim().ToLowerInvariant();
                if (name is not ("mask" or "mask-image" or "mask-mode" or "mask-composite")) continue;
                var value = declaration[(colon + 1)..].Trim();
                int rank = 2;
                int bang = value.LastIndexOf('!');
                if (bang >= 0 && value.AsSpan(bang + 1).Trim().Equals("important", StringComparison.OrdinalIgnoreCase))
                {
                    value = value[..bang].TrimEnd();
                    rank = 3;
                }
                switch (name)
                {
                    case "mask" when rank >= shorthand.Rank:
                        shorthand = new(value, rank);
                        if (rank >= images.Rank) images = new(null, rank);
                        if (rank >= modes.Rank) modes = new(null, rank);
                        if (rank >= composites.Rank) composites = new(null, rank);
                        break;
                    case "mask-image" when rank >= images.Rank: images = new(value, rank); break;
                    case "mask-mode" when rank >= modes.Rank: modes = new(value, rank); break;
                    case "mask-composite" when rank >= composites.Rank: composites = new(value, rank); break;
                }
            }

        if (shorthand.Value == null && images.Value == null) return null;
        var defaults = ParseMaskList(shorthand.Value, shorthand: true);
        var sources = images.Value == null ? defaults.Sources : ParseMaskList(images.Value, shorthand: false).Sources;
        if (sources is [null]) return null;
        // A bare SVG 1.1 presentation reference keeps the existing error handling for bad targets.
        bool legacy = images.Value == null && shorthand.Rank == 0 && defaults.LegacyReference;
        return new(sources,
            modes.Value == null ? defaults.Modes :
                InitialMaskValue(modes.Value) ? [MaskMode.MatchSource] : modes.Value.Split(',').Select(ParseMaskMode).ToArray(),
            composites.Value == null ? defaults.Composites :
                InitialMaskValue(composites.Value) ? [MaskComposite.Add] : composites.Value.Split(',').Select(ParseMaskComposite).ToArray(),
            legacy);
    }

    private static MaskStyle ParseMaskList(string value, bool shorthand)
    {
        if (value == null || InitialMaskValue(value)) return new([null], [MaskMode.MatchSource], [MaskComposite.Add], false);
        var sources = new List<string>();
        var modes = new List<MaskMode>();
        var composites = new List<MaskComposite>();
        string source = null;
        bool hasSource = false;
        MaskMode? mode = null;
        MaskComposite? composite = null;
        bool legacy = false;
        foreach (string token in MaskTokens(value).Append(","))
        {
            if (token == ",")
            {
                if ((!hasSource && mode == null && composite == null) || sources.Count >= WorkLimit) throw new Unsupported();
                legacy = sources.Count == 0 && source != null && mode == null && composite == null;
                sources.Add(source);
                modes.Add(mode ?? MaskMode.MatchSource);
                composites.Add(composite ?? MaskComposite.Add);
                source = null;
                hasSource = false;
                mode = null;
                composite = null;
            }
            else if (!hasSource && token.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                hasSource = true;
            }
            else if (!hasSource && token.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
            {
                var url = token[4..^1].Trim();
                source = url.Length > 0 && url[0] is '\'' or '"' ? url[1..^1] : url;
                hasSource = true;
            }
            else if (shorthand && mode == null && token.ToLowerInvariant() is "alpha" or "luminance" or "match-source")
            {
                mode = ParseMaskMode(token);
            }
            else if (shorthand && composite == null)
            {
                composite = ParseMaskComposite(token);
            }
            else throw new Unsupported();
        }
        return new(sources.ToArray(), modes.ToArray(), composites.ToArray(), legacy);
    }

    private static IEnumerable<string> MaskTokens(string value)
    {
        int at = 0;
        while (at < value.Length)
        {
            if (char.IsWhiteSpace(value[at])) { at++; continue; }
            int start = at++;
            if (value.AsSpan(start).StartsWith("url(", StringComparison.OrdinalIgnoreCase))
            {
                at = start + 4;
                while (at < value.Length && char.IsWhiteSpace(value[at])) at++;
                if (at < value.Length && value[at] is '\'' or '"')
                {
                    at = value.IndexOf(value[at], at + 1);
                    if (at < 0) throw new Unsupported();
                    do { at++; } while (at < value.Length && char.IsWhiteSpace(value[at]));
                }
                else at = value.IndexOf(')', at);
                if (at < 0 || at == value.Length || value[at++] != ')') throw new Unsupported();
                if (at < value.Length && !char.IsWhiteSpace(value[at]) && value[at] != ',') throw new Unsupported();
            }
            else if (value[start] != ',')
            {
                while (at < value.Length && !char.IsWhiteSpace(value[at]) && value[at] != ',') at++;
            }
            yield return value[start..at];
        }
    }

    private static bool InitialMaskValue(string value) => value.Trim().ToLowerInvariant() is "initial" or "unset";

    private static MaskMode ParseMaskMode(string value) => value.Trim().ToLowerInvariant() switch
    {
        "match-source" => MaskMode.MatchSource,
        "alpha" => MaskMode.Alpha,
        "luminance" => MaskMode.Luminance,
        _ => throw new Unsupported()
    };

    private static MaskComposite ParseMaskComposite(string value) => value.Trim().ToLowerInvariant() switch
    {
        "add" => MaskComposite.Add,
        "subtract" => MaskComposite.Subtract,
        "intersect" => MaskComposite.Intersect,
        "exclude" => MaskComposite.Exclude,
        _ => throw new Unsupported()
    };
}
