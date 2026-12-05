using Silk.NET.SDL;

namespace WindEngine.Platforms.SDL
{
    internal sealed unsafe class SdlMicrophone : IMicrophoneCapture
    {
        private readonly Sdl sdl;
        private readonly MicrophoneBuffer samples;
        private readonly AudioCallback callback;
        private PfnAudioCallback callbackPtr;
        private uint device;
        public int SampleRate { get; }

        public SdlMicrophone(Sdl sdl)
        {
            this.sdl = sdl;
            if (sdl.InitSubSystem(Sdl.InitAudio) != 0) throw new IOException(SdlHost.GetSdlError(sdl));
            try
            {
                callback = Receive;
                callbackPtr = PfnAudioCallback.From(callback);
                AudioSpec desired = new() { Freq = 48000, Format = BitConverter.IsLittleEndian ? (ushort)0x8010 : (ushort)0x9010,
                    Channels = 1, Samples = 512, Callback = callbackPtr };
                AudioSpec actual = default;
                device = sdl.OpenAudioDevice((byte*)null, 1, ref desired, ref actual, 1);
                if (device == 0) throw new IOException(SdlHost.GetSdlError(sdl));
                SampleRate = actual.Freq;
                samples = new MicrophoneBuffer(SampleRate);
                sdl.PauseAudioDevice(device, 0);
            }
            catch
            {
                Close();
                throw;
            }
        }

        private void Receive(void* user, byte* data, int bytes) => samples.Write(new ReadOnlySpan<short>(data, bytes / 2));
        public int Read(Span<short> destination)
        {
            if (sdl.GetAudioDeviceStatus(device) == AudioStatus.Stopped) throw new IOException("SDL capture device stopped.");
            return samples.Read(destination);
        }
        private void Close()
        {
            if (device != 0) sdl.CloseAudioDevice(device);
            device = 0;
            callbackPtr.Dispose();
            sdl.QuitSubSystem(Sdl.InitAudio);
        }
        public void Dispose() { if (device != 0) Close(); }
    }
}
