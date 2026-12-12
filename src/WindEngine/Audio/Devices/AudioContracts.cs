namespace WindEngine.Audio.Devices
{
    public enum AudioBus
    {
        Music,
        SoundEffects
    }

    public interface IPcmSource
    {
        bool IsActive { get; }

        void MixInto(float[] destination, int frameCount);
    }

    /// <summary>Borrowed by AudioService. The host starts, switches and disposes the output.
    /// Music control and decoding share a reentrant lock. Sound callbacks read immutable
    /// source snapshots and may still observe a source after it has been unregistered.</summary>
    public interface IAudioDevice
    {
        AudioFormat MixFormat { get; }

        void RegisterSource(IPcmSource source, AudioBus bus);
        void UnregisterSource(IPcmSource source, AudioBus bus);
        void WithAudioLock(AudioBus bus, Action action);
        bool TryWithAudioLock(AudioBus bus, Action action);
        void DiscardBufferedAudio(AudioBus bus);
        /// <summary>Commit pending transport changes and prime queued output.
        /// Output callbacks and background producers may run independently between commits.</summary>
        void PumpAudio();
    }
}
