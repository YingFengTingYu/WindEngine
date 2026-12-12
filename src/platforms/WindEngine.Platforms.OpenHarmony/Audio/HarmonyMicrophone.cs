using WindEngine.Audio.Devices;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.OpenHarmony.Audio
{
    internal sealed unsafe class HarmonyMicrophone : IMicrophoneCapture
    {
        private const string Library = "libohaudio.so";
        private readonly MicrophoneBuffer samples = new(48000);
        private GCHandle user;
        private nint capturer;
        private volatile int error;
        public int SampleRate => 48000;

        internal HarmonyMicrophone()
        {
            OH_AudioStreamBuilder* builder = null;
            try
            {
                Check(OHAudio.OH_AudioStreamBuilder_Create(&builder, OH_AudioStream_Type.AUDIOSTREAM_TYPE_CAPTURER));
                Check(OHAudio.OH_AudioStreamBuilder_SetSamplingRate(builder, SampleRate));
                Check(OHAudio.OH_AudioStreamBuilder_SetChannelCount(builder, 1));
                Check(OHAudio.OH_AudioStreamBuilder_SetSampleFormat(builder, OH_AudioStream_SampleFormat.AUDIOSTREAM_SAMPLE_S16LE));
                Check(OHAudio.OH_AudioStreamBuilder_SetEncodingType(builder, OH_AudioStream_EncodingType.AUDIOSTREAM_ENCODING_TYPE_RAW));
                Check(OH_AudioStreamBuilder_SetCapturerInfo(builder, 0)); // AUDIOSTREAM_SOURCE_TYPE_MIC
                user = GCHandle.Alloc(this);
                var callbacks = new Callbacks { Read = &OnRead, Error = &OnError };
                Check(OH_AudioStreamBuilder_SetCapturerCallback(builder, callbacks, GCHandle.ToIntPtr(user)));
                Check(OH_AudioStreamBuilder_GenerateCapturer(builder, out capturer));
                Check(OH_AudioCapturer_Start(capturer));
            }
            catch { Dispose(); throw; }
            finally { if (builder != null) OHAudio.OH_AudioStreamBuilder_Destroy(builder); }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static int OnRead(nint source, nint user, short* data, int bytes)
        {
            if (data != null && bytes > 0)
                ((HarmonyMicrophone)GCHandle.FromIntPtr(user).Target).samples.Write(new ReadOnlySpan<short>(data, bytes / 2));
            return 0;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static int OnError(nint source, nint user, int error)
        {
            ((HarmonyMicrophone)GCHandle.FromIntPtr(user).Target).error = error;
            return 0;
        }

        public int Read(Span<short> destination)
        {
            Check((OH_AudioStream_Result)error);
            return samples.Read(destination);
        }

        private static void Check(OH_AudioStream_Result result)
        {
            if (result != 0) throw new IOException($"OpenHarmony microphone failed ({result}).");
        }

        public void Dispose()
        {
            if (capturer != 0)
            {
                OH_AudioCapturer_Stop(capturer);
                OH_AudioCapturer_Release(capturer);
                capturer = 0;
            }
            if (user.IsAllocated) user.Free();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Callbacks
        {
            public delegate* unmanaged[Cdecl]<nint, nint, short*, int, int> Read;
            public nint StreamEvent, Interrupt;
            public delegate* unmanaged[Cdecl]<nint, nint, int, int> Error;
        }
        [DllImport(Library)] private static extern OH_AudioStream_Result OH_AudioStreamBuilder_SetCapturerInfo(OH_AudioStreamBuilder* builder, int source);
        [DllImport(Library)] private static extern OH_AudioStream_Result OH_AudioStreamBuilder_SetCapturerCallback(OH_AudioStreamBuilder* builder, Callbacks callbacks, nint user);
        [DllImport(Library)] private static extern OH_AudioStream_Result OH_AudioStreamBuilder_GenerateCapturer(OH_AudioStreamBuilder* builder, out nint capture);
        [DllImport(Library)] private static extern OH_AudioStream_Result OH_AudioCapturer_Start(nint capture);
        [DllImport(Library)] private static extern OH_AudioStream_Result OH_AudioCapturer_Stop(nint capture);
        [DllImport(Library)] private static extern OH_AudioStream_Result OH_AudioCapturer_Release(nint capture);
    }
}
