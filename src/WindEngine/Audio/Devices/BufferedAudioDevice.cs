using WindEngine.Audio.Mixing;

namespace WindEngine.Audio.Devices;

// Android switches producers when the output changes. Other queued devices
// use BufferedPcmBus directly. Apple AVAudioEngine schedules its own buffers.
internal interface IMusicBus : IDisposable
{
    void RegisterSource(IPcmSource source);
    void UnregisterSource(IPcmSource source);
    void WithLock(Action action);
    bool TryWithLock(Action action);
    void Discard();
    void Pump();
    void MixInto(float[] destination, int frameCount);
}

internal abstract class BufferedAudioDevice : IAudioDevice
{
    private readonly PcmSourceSet direct = new();
    protected abstract IMusicBus Music { get; }
    public abstract AudioFormat MixFormat { get; }
    public virtual IScheduledPcmOutput OpenScheduledOutput() => null;

    public void RegisterSource(IPcmSource source, AudioBus bus)
    {
        if (bus == AudioBus.Music) Music.RegisterSource(source);
        else direct.Add(source);
    }

    public void UnregisterSource(IPcmSource source, AudioBus bus)
    {
        if (bus == AudioBus.Music) Music.UnregisterSource(source);
        else direct.Remove(source);
    }

    public void WithAudioLock(AudioBus bus, Action action)
    {
        if (bus == AudioBus.Music) Music.WithLock(action);
        else direct.WithLock(action);
    }

    public bool TryWithAudioLock(AudioBus bus, Action action) =>
        bus == AudioBus.Music ? Music.TryWithLock(action) : direct.TryWithLock(action);

    public void DiscardBufferedAudio(AudioBus bus)
    {
        if (bus == AudioBus.Music) Music.Discard();
    }

    public virtual void PumpAudio() => Music.Pump();

    protected void MixInto(float[] destination, int frames)
    {
        Music.MixInto(destination, frames);
        foreach (IPcmSource source in BclCompat.ReadOnlyItems(direct.Snapshot))
            source.MixInto(destination, frames);
    }
}
