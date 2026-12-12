using System.Xml.Linq;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgMaskMath;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgSceneBuilder;
using static WindEngine.Fonts.ColorGlyphs.Svg.SvgStyleResolver;

namespace WindEngine.Fonts.ColorGlyphs.Svg;

internal sealed partial class SvgMasks
{
    private enum MaskMode { MatchSource, Alpha, Luminance }
    private enum MaskComposite { Add, Subtract, Intersect, Exclude }
    private readonly record struct MaskStyle(MaskLayerStyle[] Layers, bool LegacyReference);
    private readonly record struct MaskSource(string Reference, MaskGradient? Gradient = null)
    {
        internal bool IsNone => Reference == null && Gradient == null;
        internal bool IsImage => Gradient.HasValue || Reference?.StartsWith("data:", StringComparison.OrdinalIgnoreCase) == true;
    }
    private readonly record struct MaskLayerStyle(MaskSource Source, MaskMode Mode, MaskComposite Composite,
        MaskPosition Position, MaskSize Size, MaskRepeat Repeat, MaskGeometry Origin, MaskGeometry Clip);

    private MaskStyle? ReadMaskStyle(XElement element)
    {
        var shorthand = styles.Declaration(element, "mask");
        CssValue Longhand(string property)
        {
            var value = styles.Declaration(element, property);
            return value.Priority.CompareTo(shorthand.Priority) >= 0 ? value : default;
        }
        var images = Longhand("mask-image");
        if (shorthand == default && images == default) return null;
        var defaults = MaskValues(shorthand, ParseMaskLayer);
        var sources = images == default ? defaults.Select(layer => layer.Source).ToArray() :
            MaskValues(images, tokens => ParseMaskSource(SingleMaskToken(tokens)));
        if (sources.Length == 1 && sources[0].IsNone) return null;

        T[] Values<T>(string property, Func<MaskLayerStyle, T> fallback, Func<string[], T> parse, bool applies = true)
        {
            if (!applies) return [default];
            var value = Longhand(property);
            return value == default ? defaults.Select(fallback).ToArray() : MaskValues(value, parse);
        }

        var modes = Values("mask-mode", layer => layer.Mode, tokens => ParseMaskMode(SingleMaskToken(tokens)));
        var composites = Values("mask-composite", layer => layer.Composite, tokens => ParseMaskComposite(SingleMaskToken(tokens)));
        // Fragment references use the SVG mask element's region and coordinate systems.
        bool hasImage = sources.Any(source => source.IsImage);
        var positions = Values("mask-position", layer => layer.Position, tokens => ParseMaskPosition(tokens), hasImage);
        var sizes = Values("mask-size", layer => layer.Size, tokens => ParseMaskSize(tokens), hasImage);
        var repeats = Values("mask-repeat", layer => layer.Repeat, tokens => ParseMaskRepeat(tokens), hasImage);
        var origins = Values("mask-origin", layer => layer.Origin, tokens => ParseMaskGeometry(SingleMaskToken(tokens), allowNoClip: false), hasImage);
        var clips = Values("mask-clip", layer => layer.Clip, tokens => ParseMaskGeometry(SingleMaskToken(tokens), allowNoClip: true), hasImage);

        var layers = new MaskLayerStyle[sources.Length];
        for (int i = 0; i < layers.Length; i++)
            layers[i] = new(sources[i], modes[i % modes.Length], composites[i % composites.Length],
                positions[i % positions.Length], sizes[i % sizes.Length], repeats[i % repeats.Length],
                origins[i % origins.Length], clips[i % clips.Length]);

        // A bare SVG 1.1 presentation reference keeps the existing error handling for bad targets.
        bool legacy = images == default && shorthand.Priority == default && defaults.Length == 1 &&
            defaults[0].Source.Reference != null && MaskTokens(shorthand.Value).Take(2).Count() == 1;
        return new(layers, legacy);
    }

    private static T[] MaskValues<T>(CssValue declaration, Func<string[], T> parse)
    {
        if (declaration.Value == null || InitialMaskValue(declaration.Value)) return [default];
        try { return ParseMaskLayers(declaration.Value, parse); }
        catch (Unsupported) when (declaration.Substituted) { return [default]; }
    }

    private static T[] ParseMaskLayers<T>(string value, Func<string[], T> parse)
    {
        var layers = new List<T>();
        var tokens = new List<string>();
        foreach (string token in MaskTokens(value).Append(","))
        {
            if (token != ",")
            {
                if (tokens.Count >= WorkLimit) throw new Unsupported();
                tokens.Add(token);
                continue;
            }
            if (tokens.Count == 0 || layers.Count >= WorkLimit) throw new Unsupported();
            layers.Add(parse(tokens.ToArray()));
            tokens.Clear();
        }
        return layers.ToArray();
    }

    private static string SingleMaskToken(string[] tokens) => tokens.Length == 1 ? tokens[0] : throw new Unsupported();

    private static MaskLayerStyle ParseMaskLayer(string[] tokens)
    {
        MaskSource source = default;
        bool hasSource = false;
        MaskMode? mode = null;
        MaskComposite? composite = null;
        MaskPosition? position = null;
        MaskSize size = default;
        MaskRepeat? repeat = null;
        MaskGeometry? origin = null, clip = null;
        bool noClip = false;
        for (int i = 0; i < tokens.Length;)
        {
            string token = tokens[i++];
            if (token == "none" || token.Contains('(') && !IsMaskCalculation(token))
            {
                if (hasSource) throw new Unsupported();
                source = ParseMaskSource(token);
                hasSource = true;
            }
            else if (token is "alpha" or "luminance" or "match-source")
            {
                if (mode.HasValue) throw new Unsupported();
                mode = ParseMaskMode(token);
            }
            else if (token is "add" or "subtract" or "intersect" or "exclude")
            {
                if (composite.HasValue) throw new Unsupported();
                composite = ParseMaskComposite(token);
            }
            else if (IsMaskPositionToken(token))
            {
                if (position.HasValue) throw new Unsupported();
                int start = i - 1;
                while (i < tokens.Length && IsMaskPositionToken(tokens[i])) i++;
                position = ParseMaskPosition(tokens.AsSpan(start, i - start));
                if (i < tokens.Length && tokens[i] == "/")
                {
                    start = ++i;
                    while (i < tokens.Length && IsMaskSizeToken(tokens[i])) i++;
                    size = ParseMaskSize(tokens.AsSpan(start, i - start));
                }
            }
            else if (IsMaskRepeatToken(token))
            {
                if (repeat.HasValue) throw new Unsupported();
                int start = i - 1;
                while (i < tokens.Length && IsMaskRepeatToken(tokens[i])) i++;
                repeat = ParseMaskRepeat(tokens.AsSpan(start, i - start));
            }
            else if (token == "no-clip")
            {
                if (clip.HasValue || noClip) throw new Unsupported();
                noClip = true;
            }
            else if (origin == null) origin = ParseMaskGeometry(token, allowNoClip: false);
            else if (clip == null && !noClip) clip = ParseMaskGeometry(token, allowNoClip: false);
            else throw new Unsupported();
        }
        return new(source, mode ?? default, composite ?? default, position ?? default, size, repeat ?? default,
            origin ?? default, noClip ? MaskGeometry.NoClip : clip ?? origin ?? default);
    }

    private static MaskSource ParseMaskSource(string token)
    {
        if (token == "none") return default;
        if (!token.StartsWith("url(", StringComparison.OrdinalIgnoreCase)) return new(null, ParseMaskGradient(token));
        var url = token[4..^1].Trim();
        return new(url.Length > 0 && url[0] is '\'' or '"' ? url[1..^1] : url);
    }

    internal static IEnumerable<string> MaskTokens(string value)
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
                if (at < value.Length && !char.IsWhiteSpace(value[at]) && value[at] is not (',' or '/')) throw new Unsupported();
                yield return value[start..at];
            }
            else
            {
                if (value[start] is not (',' or '/'))
                {
                    while (at < value.Length && !char.IsWhiteSpace(value[at]) && value[at] is not (',' or '/' or '(')) at++;
                    if (at < value.Length && value[at] == '(')
                    {
                        int depth = 1;
                        while (++at < value.Length && depth > 0)
                        {
                            if (value[at] == '(') depth++;
                            else if (value[at] == ')') depth--;
                        }
                        if (depth != 0) throw new Unsupported();
                        yield return value[start..at];
                        continue;
                    }
                }
                yield return value[start..at].ToLowerInvariant();
            }
        }
    }

    private static bool InitialMaskValue(string value) => value.Trim().ToLowerInvariant() is "initial" or "unset";

    private static MaskMode ParseMaskMode(string value) => value switch
    {
        "match-source" => MaskMode.MatchSource,
        "alpha" => MaskMode.Alpha,
        "luminance" => MaskMode.Luminance,
        _ => throw new Unsupported()
    };

    private static MaskComposite ParseMaskComposite(string value) => value switch
    {
        "add" => MaskComposite.Add,
        "subtract" => MaskComposite.Subtract,
        "intersect" => MaskComposite.Intersect,
        "exclude" => MaskComposite.Exclude,
        _ => throw new Unsupported()
    };
}
