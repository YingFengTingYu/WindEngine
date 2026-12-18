using SDL;
using static SDL.SDL3;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Mixing;
namespace WindEngine.Hosts.SDL3.Audio
{
    using WindEngine;
    using System;
    using System.Runtime.CompilerServices;
    using System.Runtime.InteropServices;

    internal unsafe sealed class SdlAudioEngine : BufferedAudioDevice, IDisposable
    {
        public const int SampleRate = 44100;
        public const int Channels = 2;
        private const int FramesPerBuffer = 512;
        private GCHandle callbackContext;
        protected override IMusicBus Music => musicBus;
        private readonly BufferedPcmBus musicBus;
        private readonly AudioOutputLimiter limiter;
        private SDL_AudioStream* stream;
        private readonly float[] mixBuffer;
        private readonly short[] pcm = new short[FramesPerBuffer * Channels];
        private bool disposed;
        public SdlAudioEngine()
        {
            callbackContext = GCHandle.Alloc(this);
            try
            {
                SDL_AudioSpec desired = new() { freq = SampleRate, channels = Channels, format = SDL_AUDIO_S16 };
                stream = SDL_OpenAudioDeviceStream(SDL_AUDIO_DEVICE_DEFAULT_PLAYBACK, &desired, &FillAudio, GCHandle.ToIntPtr(callbackContext));
                if (stream == null)
                {
                    throw new InvalidOperationException(SDL_GetError());
                }

                AudioFormat mixFormat = new(SampleRate, Channels);
                int musicTargetFrames = Math.Max(FramesPerBuffer * 4, SampleRate / 8);
                musicBus = new BufferedPcmBus(mixFormat, FramesPerBuffer, musicTargetFrames, musicTargetFrames * 2 + FramesPerBuffer, useBackgroundThread: true);
                limiter = new AudioOutputLimiter(SampleRate);
                mixBuffer = new float[FramesPerBuffer * Channels];
                if (!SDL_ResumeAudioStreamDevice(stream))
                {
                    throw new InvalidOperationException(SDL_GetError());
                }
            }
            catch (Exception error)
            {
                throw DisposalBatch.Preserve(error, Dispose);
            }
        }

        public override AudioFormat MixFormat => new(SampleRate, Channels);

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            if (stream != null)
            {
                SDL_DestroyAudioStream(stream);
                stream = null;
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
        private static void FillAudio(nint userData, SDL_AudioStream* stream, int additional, int total)
        {
            try
            {
                var audio = (SdlAudioEngine)GCHandle.FromIntPtr(userData).Target;
                while (additional > 0)
                {
                    int frames = Math.Min(FramesPerBuffer, (additional - 1) / (Channels * sizeof(short)) + 1);
                    int count = frames * Channels;
                    Array.Clear(audio.mixBuffer, 0, count);
                    audio.MixInto(audio.mixBuffer, frames);
                    audio.limiter.ConvertToPcm16(audio.mixBuffer.AsSpan(0, count), audio.pcm.AsSpan(0, count), frames);
                    fixed (short* data = audio.pcm)
                    {
                        if (!SDL_PutAudioStreamData(stream, (nint)data, count * sizeof(short)))
                        {
                            return;
                        }
                    }
                    additional -= count * sizeof(short);
                }
            }
            catch (Exception error) { System.Diagnostics.Trace.WriteLine(error); }
        }
    }
}
