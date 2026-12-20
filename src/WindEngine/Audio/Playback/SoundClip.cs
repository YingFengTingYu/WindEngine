#nullable enable annotations
using WindEngine.Audio.Decoding;
using WindEngine.Audio.Mixing;

namespace WindEngine.Audio.Playback;

/// <summary>Owns the decoded PCM and the lifetime of all instances created from it.</summary>
public sealed class SoundClip : IDisposable
{
    private Pcm16SoundBuffer buffer;
    internal SoundMixer Mixer { get; }
    internal HashSet<SoundInstance> Instances { get; } = [];

    internal SoundClip(SoundMixer mixer, Pcm16SoundBuffer buffer)
    {
        Mixer = mixer;
        this.buffer = buffer;
    }

    /// <summary>Borrowed read-only PCM at the original sample rate.</summary>
    public Pcm16SoundBuffer Buffer => buffer ?? throw new ObjectDisposedException(nameof(SoundClip));

    /// <summary>Reserve a channel now, or return null if all are occupied.
    /// Stop and completion return the channel. A replay competes for a new one.</summary>
    public SoundInstance? CreateInstance() => Mixer.Create(this, reserve: true);

    /// <summary>Prepare without reserving a channel. Play can fail and be retried.</summary>
    public SoundInstance CreateReusableInstance() => Mixer.Create(this, reserve: false);

    public void Dispose() => Mixer.Unload(this);

    internal void ReleaseBuffer() => buffer = null;
}
