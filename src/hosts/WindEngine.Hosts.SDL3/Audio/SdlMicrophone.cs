using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SDL;
using static SDL.SDL3;
using WindEngine.Audio.Devices;

namespace WindEngine.Hosts.SDL3.Audio
{
    internal sealed unsafe class SdlMicrophone : IMicrophoneCapture
    {
        private readonly MicrophoneBuffer samples = new(48000);
        private SDL_AudioStream* stream;
        private GCHandle context;
        private volatile string failure;
        public int SampleRate => 48000;

        public SdlMicrophone()
        {
            if (!SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_AUDIO))
            {
                throw new IOException(SDL_GetError());
            }

            try
            {
                context = GCHandle.Alloc(this);
                SDL_AudioSpec desired = new() { freq = SampleRate, channels = 1, format = SDL_AUDIO_S16 };
                stream = SDL_OpenAudioDeviceStream(SDL_AUDIO_DEVICE_DEFAULT_RECORDING, &desired, &Receive, GCHandle.ToIntPtr(context));
                if (stream == null || !SDL_ResumeAudioStreamDevice(stream))
                {
                    throw new IOException(SDL_GetError());
                }
            }
            catch
            {
                Close();
                throw;
            }
        }

        // Drain every callback even if the application has paused reads. Keep only the last second.
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Receive(nint userData, SDL_AudioStream* stream, int additional, int total)
        {
            var capture = (SdlMicrophone)GCHandle.FromIntPtr(userData).Target;
            short* data = stackalloc short[1024];
            while (total > 0)
            {
                int read = SDL_GetAudioStreamData(stream, (nint)data, Math.Min(total, 1024 * sizeof(short)));
                if (read < 0)
                {
                    capture.failure = SDL_GetError();
                }

                if (read <= 0)
                {
                    break;
                }

                capture.samples.Write(new ReadOnlySpan<short>(data, read / sizeof(short)));
                total -= read;
            }
        }

        public int Read(Span<short> destination)
        {
            ObjectDisposedException.ThrowIf(stream == null, this);
            if (failure != null)
            {
                throw new IOException(failure);
            }

            return samples.Read(destination);
        }

        private void Close()
        {
            if (stream != null)
            {
                SDL_DestroyAudioStream(stream);
            }

            stream = null;
            if (context.IsAllocated)
            {
                context.Free();
            }

            SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_AUDIO);
        }

        public void Dispose()
        {
            if (stream != null)
            {
                Close();
            }
        }
    }
}
