namespace WindEngine.Platforms.SDL
{
    using Silk.NET.Core.Native;
    using Silk.NET.SDL;
    using WindEngine;
    using System;

    internal unsafe sealed class SdlAudioEngine : IAudioDevice, IDisposable
    {
        public const int SampleRate = 44100;
        public const int Channels = 2;
        private const ushort AudioS16Lsb = 0x8010;
        private const int AudioAllowFrequencyChange = 0x00000001;
        private const int FramesPerBuffer = 512;
        private readonly Sdl sdl;
        private readonly AudioCallback callback;
        private readonly PfnAudioCallback callbackPtr;
        private readonly PcmSourceSet sounds = new();
        private readonly BufferedPcmBus musicBus;
        private readonly AudioOutputLimiter limiter;
        private uint deviceId;
        private readonly float[] mixBuffer;
        private readonly int outputSampleRate;
        private bool disposed;
        public SdlAudioEngine(Sdl sdl)
        {
            this.sdl = sdl;
            callback = FillAudio;
            callbackPtr = PfnAudioCallback.From(callback);
            AudioSpec desired = new()
            {
                Freq = SampleRate,
                Format = AudioS16Lsb,
                Channels = Channels,
                Samples = FramesPerBuffer,
                Callback = callbackPtr,
                Userdata = null
            };
            AudioSpec obtained = default;
            deviceId = sdl.OpenAudioDevice((byte*)null, 0, ref desired, ref obtained, AudioAllowFrequencyChange);
            if (deviceId == 0)
            {
                callbackPtr.Dispose();
                throw new InvalidOperationException("SDL audio device open failed: " + GetSdlError());
            }

            outputSampleRate = obtained.Freq > 0 ? obtained.Freq : SampleRate;
            AudioFormat mixFormat = new(outputSampleRate, Channels);
            bool supportsThreads = true;
            int musicTargetFrames = Math.Max(FramesPerBuffer * 4, outputSampleRate / 8);
            musicBus = new BufferedPcmBus(mixFormat, FramesPerBuffer, musicTargetFrames, musicTargetFrames * 2 + FramesPerBuffer, supportsThreads);
            limiter = new AudioOutputLimiter(outputSampleRate);
            mixBuffer = new float[FramesPerBuffer * Channels];
            sdl.PauseAudioDevice(deviceId, 0);
        }

        public AudioFormat MixFormat => new(outputSampleRate, Channels);

        public void RegisterSource(IPcmSource source, AudioBus bus)
        {
            if (bus == AudioBus.Music)
            {
                musicBus.RegisterSource(source);
            }
            else
            {
                sounds.Add(source);
            }
        }

        public void UnregisterSource(IPcmSource source, AudioBus bus)
        {
            if (bus == AudioBus.Music)
            {
                musicBus.UnregisterSource(source);
            }
            else
            {
                sounds.Remove(source);
            }
        }

        public void WithAudioLock(AudioBus bus, Action action)
        {
            if (bus == AudioBus.Music)
            {
                musicBus.WithLock(action);
            }
            else
            {
                sounds.WithLock(action);
            }
        }

        public bool TryWithAudioLock(AudioBus bus, Action action)
        {
            return bus == AudioBus.Music ? musicBus.TryWithLock(action) : sounds.TryWithLock(action);
        }

        public void DiscardBufferedAudio(AudioBus bus)
        {
            if (bus == AudioBus.Music)
            {
                musicBus.Discard();
            }
        }

        public void PumpAudio()
        {
            musicBus.Pump();
        }

        public void FlushAudio()
        {
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            if (deviceId != 0)
            {
                sdl.PauseAudioDevice(deviceId, 1);
                sdl.CloseAudioDevice(deviceId);
                deviceId = 0;
            }

            musicBus.Dispose();
            callbackPtr.Dispose();
        }

        private void FillAudio(void* userdata, byte* stream, int length)
        {
            int sampleCount = length / sizeof(short);
            if (sampleCount <= 0)
            {
                return;
            }

            Span<short> output = new(stream, sampleCount);
            int outputSampleOffset = 0;
            while (outputSampleOffset < sampleCount)
            {
                int blockSampleCount = Math.Min(mixBuffer.Length, sampleCount - outputSampleOffset);
                blockSampleCount -= blockSampleCount % Channels;
                if (blockSampleCount <= 0)
                {
                    output[outputSampleOffset..].Clear();
                    break;
                }

                Array.Clear(mixBuffer, 0, blockSampleCount);
                int frameCount = blockSampleCount / Channels;
                musicBus.MixInto(mixBuffer, frameCount);
                ReadOnlySpan<IPcmSource> soundSnapshot = sounds.Snapshot;
                for (int i = 0; i < soundSnapshot.Length; i++)
                {
                    soundSnapshot[i].MixInto(mixBuffer, frameCount);
                }

                limiter.ConvertToPcm16(mixBuffer.AsSpan(0, blockSampleCount), output.Slice(outputSampleOffset, blockSampleCount), frameCount);
                outputSampleOffset += blockSampleCount;
            }
        }

        private string GetSdlError()
        {
            byte* error = sdl.GetError();
            return error == null ? string.Empty : SilkMarshal.PtrToString((nint)error) ?? string.Empty;
        }
    }
}
