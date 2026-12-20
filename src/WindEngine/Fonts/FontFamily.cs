using System.Text.Json.Serialization;

namespace WindEngine.Fonts;

public sealed record FontFaceRequest(int Weight = 400, float Width = 100, bool Italic = false)
{
    public IReadOnlyDictionary<string, bool>? Features { get; init; }
    /// <summary>Zero disables a feature. Positive values select one-based alternates. These values override Features for the same tag.</summary>
    public IReadOnlyDictionary<string, int>? FeatureValues { get; init; }
    public IReadOnlyDictionary<string, float>? Axes { get; init; }
    /// <summary>Zero-based CPAL palette for imported faces. A face without the selected palette uses its first palette.</summary>
    public int? PaletteIndex { get; init; }

    internal static void ValidateAxes(IEnumerable<KeyValuePair<string, float>>? axes)
    {
        if (axes == null) return;
        foreach (var (tag, value) in axes)
            if (tag.Length != 4 || tag.Any(c => c is < ' ' or > '~') || !float.IsFinite(value))
                throw new ArgumentException("A variation axis requires a four-character tag and finite value.");
    }

    internal void Validate()
    {
        FontFeatureSettings.Validate(Features);
        FontFeatureSettings.ValidateValues(FeatureValues);
        ValidateAxes(Axes);
        if (PaletteIndex is < 0 or >= ushort.MaxValue) throw new ArgumentOutOfRangeException(nameof(PaletteIndex));
        if (Weight is < 1 or > 1000 || !float.IsFinite(Width) || Width <= 0)
            throw new ArgumentOutOfRangeException(nameof(FontFaceRequest), "Weight must be 1–1000 and width a positive percentage.");
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record FontFamilyMember
{
    [JsonPropertyName("resource")]
    public string Resource { get; set; } = string.Empty;
    [JsonPropertyName("weight")]
    public int Weight { get; set; } = 400;
    [JsonPropertyName("width")]
    public float Width { get; set; } = 100;
    [JsonPropertyName("italic")]
    public bool Italic { get; set; }

    // CSS family matching prioritizes stretch, then style, then weight. Declaration order breaks ties.
    internal (int, float, bool, int, int) Rank(FontFaceRequest request)
    {
        int weightGroup = request.Weight switch
        {
            >= 400 and <= 500 => Weight >= request.Weight && Weight <= 500 ? 0 : Weight < request.Weight ? 1 : 2,
            < 400 => Weight <= request.Weight ? 0 : 1,
            _ => Weight >= request.Weight ? 0 : 1
        };
        bool preferredWidth = request.Width <= 100 ? Width <= request.Width : Width >= request.Width;
        return (preferredWidth ? 0 : 1, Math.Abs(Width - request.Width), Italic != request.Italic, weightGroup, Math.Abs(Weight - request.Weight));
    }
}
