using System.Text.Json;
using System.Text.Json.Serialization;

namespace WindEngine.Graphics.Imaging;

/// <summary>Image grid animation in a WindPack manifest or a player pack. Times use the caller's clock.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ImageAnimationDefinition(string Type = "loop", int FrameDelay = 1,
    int[]? FrameMap = null, int[]? PerFrameDelay = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int BeginFrameTime = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int EndFrameTime = 0)
{
    // Pack verification compares independently decoded manifest and catalog layouts.
    public bool Equals(ImageAnimationDefinition? other) =>
        other != null && Type == other.Type && FrameDelay == other.FrameDelay &&
        BeginFrameTime == other.BeginFrameTime && EndFrameTime == other.EndFrameTime &&
        FrameMap.AsSpan().SequenceEqual(other.FrameMap) && PerFrameDelay.AsSpan().SequenceEqual(other.PerFrameDelay);

    public override int GetHashCode() => HashCode.Combine(Type, FrameDelay, BeginFrameTime, EndFrameTime,
        FrameMap?.Length ?? 0, PerFrameDelay?.Length ?? 0);

    internal static ImageAnimationDefinition Parse(string id, string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, ImageAnimationJson.Default.ImageAnimationDefinition)
                ?? throw new InvalidDataException($"Expected an animInfo object for {id}.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Invalid animInfo for {id}: {ex.Message}", ex);
        }
    }

    internal string ToJson() => JsonSerializer.Serialize(this, ImageAnimationJson.Default.ImageAnimationDefinition);

    internal AnimInfo? Create(string id, int cells)
    {
        var type = Type switch
        {
            "once" => AnimType.Once,
            "loop" => AnimType.Loop,
            "pingPong" => AnimType.PingPong,
            "none" => AnimType.None,
            _ => throw new InvalidDataException($"Unknown animInfo.type for {id}: {Type}.")
        };
        if (type == AnimType.None)
        {
            if (FrameDelay != 1 || FrameMap != null || PerFrameDelay != null || BeginFrameTime != 0 || EndFrameTime != 0)
                throw new InvalidDataException($"Disabled animInfo cannot specify playback settings for {id}.");
            return null;
        }

        // Bound the expanded sequence before Compute allocates frame and deadline arrays.
        long count = FrameMap is { Length: > 0 } ? FrameMap.Length :
            type == AnimType.PingPong && cells > 2 ? 2L * (cells - 1) : cells;
        if (count > 65536 || FrameMap?.Any(i => i < 0 || i >= cells) == true)
            throw new InvalidDataException($"Invalid animInfo frame sequence for {id} (maximum 65536 frames).");
        if (FrameDelay < 1 || BeginFrameTime < 0 || EndFrameTime < 0 ||
            PerFrameDelay?.Length > count || PerFrameDelay?.Any(t => t < 0) == true)
            throw new InvalidDataException($"Invalid animInfo timing for {id}.");

        var animation = new AnimInfo { AnimType = type, FrameDelay = FrameDelay };
        if (FrameMap != null) animation.FrameMap.AddRange(FrameMap);
        if (PerFrameDelay != null) animation.PerFrameDelay.AddRange(PerFrameDelay);
        try
        {
            animation.Compute(cells, BeginFrameTime, EndFrameTime);
        }
        catch (OverflowException ex)
        {
            throw new InvalidDataException($"Animation duration exceeds Int32 for {id}.", ex);
        }
        return animation;
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ImageAnimationDefinition))]
internal partial class ImageAnimationJson : JsonSerializerContext { }
