using System;
using Microsoft.Xna.Framework.Audio;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Mixing;

namespace WindEngine.Platforms.WP7
{
    /// <summary>Game-thread PCM output. Each bus has its own discardable XNA queue.</summary>
    public sealed class XnaAudioDevice : IAudioDevice, IDisposable
    {
        private const int Rate = 44100;
        private const int Frames = 1024;
        private const int QueueDepth = 3;
        private readonly Bus direct = new();
        private readonly Bus music = new();

        private sealed class Bus
        {
            internal readonly PcmSourceSet Sources = new();
            private readonly AudioOutputLimiter limiter = new(Rate);
            private readonly float[] mix = new float[Frames * 2];
            private readonly short[] pcm = new short[Frames * 2];
            private readonly byte[] bytes = new byte[Frames * 4];
            private DynamicSoundEffectInstance output;
            private bool disposed;

            internal void Pump()
            {
                if (disposed) throw new ObjectDisposedException(nameof(XnaAudioDevice));
                var sources = Sources.Snapshot;
                if (sources.Length == 0) return;
                output ??= new DynamicSoundEffectInstance(Rate, AudioChannels.Stereo);
                int missing = QueueDepth - output.PendingBufferCount;
                for (int i = 0; i < missing; i++)
                {
                    Array.Clear(mix, 0, mix.Length);
                    for (int n = 0; n < sources.Length; n++) sources[n].MixInto(mix, Frames);
                    limiter.ConvertToPcm16(new ReadOnlySpan<float>(mix), new Span<short>(pcm), Frames);
                    System.Buffer.BlockCopy(pcm, 0, bytes, 0, bytes.Length);
                    output.SubmitBuffer(bytes);
                }
                if (output.State == SoundState.Stopped && output.PendingBufferCount > 0) output.Play();
            }

            internal void Discard()
            {
                var previous = output;
                output = null;
                previous?.Dispose();
            }

            internal void Close() { disposed = true; Discard(); }
        }

        public AudioFormat MixFormat { get; } = new(Rate, 2);
        public IScheduledPcmOutput? OpenScheduledOutput() => null;
        private Bus Select(AudioBus bus) => bus == AudioBus.Music ? music : direct;
        public void RegisterSource(IPcmSource source, AudioBus bus) => Select(bus).Sources.Add(source);
        public void UnregisterSource(IPcmSource source, AudioBus bus) => Select(bus).Sources.Remove(source);
        public void WithAudioLock(AudioBus bus, Action action) => Select(bus).Sources.WithLock(action);
        public bool TryWithAudioLock(AudioBus bus, Action action) => Select(bus).Sources.TryWithLock(action);
        public void DiscardBufferedAudio(AudioBus bus)
        {
            var target = Select(bus);
            target.Sources.WithLock(target.Discard);
        }
        public void PumpAudio()
        {
            music.Sources.WithLock(music.Pump);
            direct.Sources.WithLock(direct.Pump);
        }
        public void Dispose()
        {
            try { music.Sources.WithLock(music.Close); }
            finally { direct.Sources.WithLock(direct.Close); }
        }
    }
}
