#nullable enable annotations
namespace WindEngine.Audio.Devices
{
    public enum AudioBus
    {
        /// <summary>Streaming decoders. The device may mix and queue these ahead.</summary>
        Music,
        /// <summary>Prepared samples mixed at output, after the music queue. Never decode or wait in MixInto.</summary>
        Direct
    }

    public interface IPcmSource
    {
        bool IsActive { get; }

        void MixInto(float[] destination, int frameCount);
    }

    /// <summary>Independent, cancelable output for hosts that schedule PCM ahead of playback.
    /// Times are frame offsets from the first running clock observation after each reset.
    /// Called only by the owner thread. Submit copies interleaved samples at the device format.</summary>
    public interface IScheduledPcmOutput : IDisposable
    {
        /// <summary>Null while playback is unavailable, for example before user activation.</summary>
        long? PlayedFrames { get; }
        float Volume { set; }
        void Submit(long startFrame, ReadOnlySpan<float> samples);
        void Reset();
    }

    /// <summary>Borrowed by AudioService. The host starts, switches and disposes the output.
    /// Music control and decoding share a reentrant lock. Direct callbacks read immutable
    /// source snapshots and may still observe a source after it has been unregistered.</summary>
    public interface IAudioDevice
    {
        AudioFormat MixFormat { get; }

        /// <summary>Hosts with an additional software output queue can provide an isolated
        /// timeline for synchronized streams. Pull devices use AudioBus.Direct instead.</summary>
        IScheduledPcmOutput? OpenScheduledOutput() => null;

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
