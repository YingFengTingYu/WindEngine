namespace WindEngine.Platforms.SDL
{
    using WindEngine;
    using System;
    using System.Runtime.CompilerServices;
    using System.Runtime.InteropServices;

    internal unsafe sealed class SdlAudioEngine : IAudioDevice, IDisposable
    {
        public const int SampleRate = 44100;
        public const int Channels = 2;
        private const int FramesPerBuffer = 512;
        private GCHandle callbackContext;
        private readonly PcmSourceSet sounds = new();
        private readonly BufferedPcmBus musicBus;
        private readonly AudioOutputLimiter limiter;
        private uint deviceId;
        private readonly float[] mixBuffer;
        private readonly int outputSampleRate;
        private bool disposed;
        public SdlAudioEngine()
        {
            callbackContext = GCHandle.Alloc(this);
            try
            {
                SdlAudioSpec desired = new()
                {
                    Frequency = SampleRate,
                    Format = SdlNative.AudioS16System,
                    Channels = Channels,
                    Samples = FramesPerBuffer,
                    Callback = &FillAudio,
                    UserData = (void*)GCHandle.ToIntPtr(callbackContext)
                };
                deviceId = SdlNative.OpenAudioDevice(null, 0, in desired, out SdlAudioSpec obtained, SdlNative.AudioAllowFrequencyChange);
                if (deviceId == 0)
                {
                    throw new InvalidOperationException("SDL audio device open failed: " + SdlNative.GetErrorMessage());
                }

                outputSampleRate = obtained.Frequency > 0 ? obtained.Frequency : SampleRate;
                AudioFormat mixFormat = new(outputSampleRate, Channels);
                int musicTargetFrames = Math.Max(FramesPerBuffer * 4, outputSampleRate / 8);
                musicBus = new BufferedPcmBus(mixFormat, FramesPerBuffer, musicTargetFrames, musicTargetFrames * 2 + FramesPerBuffer, useBackgroundThread: true);
                limiter = new AudioOutputLimiter(outputSampleRate);
                mixBuffer = new float[FramesPerBuffer * Channels];
                SdlNative.PauseAudioDevice(deviceId, 0);
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, Dispose);
            }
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
                SdlNative.PauseAudioDevice(deviceId, 1);
                SdlNative.CloseAudioDevice(deviceId);
                deviceId = 0;
            }

            try
            {
                musicBus?.Dispose();
            }
            finally
            {
                callbackContext.Free();
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void FillAudio(void* userData, byte* stream, int length)
        {
            var audio = (SdlAudioEngine)GCHandle.FromIntPtr((nint)userData).Target;
            audio.MixAudio(stream, length);
        }

        private void MixAudio(byte* stream, int length)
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
    }
}
