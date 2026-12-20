#nullable enable annotations
using WindEngine.Resources;

namespace WindEngine.Video;

/// <summary>Encoded video. Each opener gets an independent seekable stream, relative to the clip.</summary>
public sealed class VideoClip
{
    private Func<Stream> open;
    internal VideoClip(Func<Stream> open) => this.open = open;
    public Stream OpenRead() => (open ?? throw new ObjectDisposedException(nameof(VideoClip)))();
    internal void Unload() => open = null;
}

public sealed class VideoClipLoader : IResourceLoader<VideoClip>
{
    public const string ResourceType = "wind.video";
    public string Type => ResourceType;
    public int FormatVersion => 1;
    public ResourcePayloadUsage PayloadUsage => ResourcePayloadUsage.Streamed;

    public VideoClip Load(ResourceLoadContext context, ResourcePayload payload) => new(payload.OpenRead);

    public void Unload(VideoClip clip) => clip.Unload();
}
