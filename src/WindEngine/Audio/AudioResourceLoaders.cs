#nullable enable annotations
using WindEngine.Audio.Playback;
using WindEngine.Resources;

namespace WindEngine.Audio;

public sealed class SoundResourceLoader(AudioService audio) : IResourceLoader<SoundClip>
{
    public string Type => "wind.sound";
    public int FormatVersion => 1;

    public SoundClip Load(ResourceLoadContext context, ResourcePayload payload)
    {
        try { return audio.LoadSound(payload.Bytes); }
        catch (InvalidDataException error)
        {
            throw new InvalidDataException($"Unable to load sound {context.Descriptor.Id}.", error);
        }
    }
}

public sealed class MusicResourceLoader(AudioService audio) : IResourceLoader<MusicTrack>
{
    public string Type => "wind.music";
    public int FormatVersion => 1;

    public MusicTrack Load(ResourceLoadContext context, ResourcePayload payload)
    {
        string extension = context.Descriptor.Properties.GetValueOrDefault("extension") ?? Path.GetExtension(context.Descriptor.Path);
        try
        {
            var bytes = payload.Bytes;
            var track = audio.LoadMusic(bytes, extension);
            if (!track.CanCreateLayer) track.ReopenResource = () => audio.LoadMusic(bytes, extension);
            return track;
        }
        catch (Exception error) when (error is NotSupportedException or InvalidDataException)
        {
            throw new InvalidDataException($"Unable to load music {context.Descriptor.Id}: {error.Message}", error);
        }
    }
}
