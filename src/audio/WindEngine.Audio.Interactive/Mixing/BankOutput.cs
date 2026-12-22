using WindEngine.Audio.Devices;
using WindEngine.Audio.Mixing;

namespace WindEngine.Audio.Interactive;

// One registration per output path, independent of the number of scene objects.
// The host owns the actual output and its music lock.
internal sealed class BankOutput(AudioService service) : IAudioDevice
{
    private readonly Group direct = new(service), music = new(service);
    public AudioFormat MixFormat => service.Device.MixFormat;
    private Group Sources(AudioBus bus) => bus == AudioBus.Direct ? direct : music;

    public void RegisterSource(IPcmSource source, AudioBus bus)
    {
        var group = Sources(bus);
        group.Sources.Add(source);
        if (group.Sources.Snapshot.Length != 1) return;
        try { service.Device.RegisterSource(group, bus); }
        catch (Exception error)
        {
            group.Sources.Remove(source);
            throw DisposalBatch.Preserve(error, () => service.Device.UnregisterSource(group, bus));
        }
    }

    public void UnregisterSource(IPcmSource source, AudioBus bus)
    {
        var group = Sources(bus);
        group.Sources.Remove(source);
        if (group.Sources.Snapshot.IsEmpty) service.Device.UnregisterSource(group, bus);
    }

    public void WithAudioLock(AudioBus bus, Action action) => service.Device.WithAudioLock(bus, action);
    public bool TryWithAudioLock(AudioBus bus, Action action) => service.Device.TryWithAudioLock(bus, action);
    public void DiscardBufferedAudio(AudioBus bus) => service.Device.DiscardBufferedAudio(bus);
    public void PumpAudio() => service.Device.PumpAudio();

    private sealed class Group(AudioService service) : IPcmSource
    {
        internal readonly PcmSourceSet Sources = new();
        public bool IsActive
        {
            get
            {
                if (!service.Active) return false;
                foreach (var source in Sources.Snapshot)
                    if (source.IsActive) return true;
                return false;
            }
        }

        public void MixInto(float[] destination, int frameCount)
        {
            if (!service.Active) return;
            foreach (var source in Sources.Snapshot)
                if (source.IsActive) source.MixInto(destination, frameCount);
        }
    }
}
