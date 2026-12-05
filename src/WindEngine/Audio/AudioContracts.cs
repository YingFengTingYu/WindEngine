using System;
using System.Collections.Generic;

namespace WindEngine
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

    public interface IAudioVoice
    {
        void Release();
        void AdjustPitch(double semitoneSteps);
        void SetVolume(double volume);
        void SetPan(int pan);
        bool Play(bool looping);
        void Stop();
        bool IsPlaying();
        void Pause() { }
        void Resume() { }
        bool IsPaused => false;
        void Apply3D(in AudioListener listener, in AudioEmitter emitter) =>
            throw new NotSupportedException("This sound implementation does not support spatial mixing.");
        void Clear3D() { }
    }

    public abstract class AudioVoice : SoundInstance
    {
        public abstract uint SoundId { get; }
        public abstract IAudioBuffer Buffer { get; }
        public abstract bool IsLooping { get; }

        public abstract void RefreshState();
    }

    public interface IAudioVoiceFactory
    {
        int MaxActiveVoices { get; }

        IAudioBuffer CreateBuffer(ReadOnlyMemory<byte> data);
        AudioVoice CreateVoice(uint soundId, IAudioBuffer buffer, Func<double> masterVolumeProvider);
        void DestroyVoice(AudioVoice voice);
        void StopAllVoices(IReadOnlyCollection<AudioVoice> voices);
        bool IsStoppingVoice(AudioVoice voice);
        void Reset();
        void Update();
        void Flush();
    }

    public interface IAudioDevice
    {
        AudioFormat MixFormat { get; }

        void RegisterSource(IPcmSource source, AudioBus bus);
        void UnregisterSource(IPcmSource source, AudioBus bus);
        void WithAudioLock(AudioBus bus, Action action);
        bool TryWithAudioLock(AudioBus bus, Action action);
        void DiscardBufferedAudio(AudioBus bus);
        void PumpAudio();
        void FlushAudio();
    }
}
