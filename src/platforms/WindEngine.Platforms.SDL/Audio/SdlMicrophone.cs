using WindEngine.Audio.Devices;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.SDL.Audio
{
    internal sealed unsafe class SdlMicrophone : IMicrophoneCapture
    {
        private readonly MicrophoneBuffer samples;
        private GCHandle callbackContext;
        private uint device;
        public int SampleRate { get; }

        public SdlMicrophone()
        {
            if (SdlNative.InitSubSystem(SdlNative.InitAudio) != 0) throw new IOException(SdlNative.GetErrorMessage());
            try
            {
                callbackContext = GCHandle.Alloc(this);
                SdlAudioSpec desired = new()
                {
                    Frequency = 48000,
                    Format = SdlNative.AudioS16System,
                    Channels = 1,
                    Samples = 512,
                    Callback = &Receive,
                    UserData = (void*)GCHandle.ToIntPtr(callbackContext)
                };
                device = SdlNative.OpenAudioDevice(null, 1, in desired, out SdlAudioSpec actual, SdlNative.AudioAllowFrequencyChange);
                if (device == 0) throw new IOException(SdlNative.GetErrorMessage());
                SampleRate = actual.Frequency;
                samples = new MicrophoneBuffer(SampleRate);
                SdlNative.PauseAudioDevice(device, 0);
            }
            catch
            {
                Close();
                throw;
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Receive(void* userData, byte* data, int bytes)
        {
            var microphone = (SdlMicrophone)GCHandle.FromIntPtr((nint)userData).Target;
            microphone.samples.Write(new ReadOnlySpan<short>(data, bytes / sizeof(short)));
        }

        public int Read(Span<short> destination)
        {
            if (SdlNative.GetAudioDeviceStatus(device) == SdlAudioStatus.Stopped) throw new IOException("SDL capture device stopped.");
            return samples.Read(destination);
        }
        private void Close()
        {
            if (device != 0) SdlNative.CloseAudioDevice(device);
            device = 0;
            if (callbackContext.IsAllocated) callbackContext.Free();
            SdlNative.QuitSubSystem(SdlNative.InitAudio);
        }
        public void Dispose() { if (device != 0) Close(); }
    }
}
