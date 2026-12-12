using WindEngine.Audio.Devices;
using global::Android.Media;
using global::Android.App;

[assembly: UsesPermission(global::Android.Manifest.Permission.RecordAudio)]
[assembly: UsesFeature("android.hardware.microphone", Required = false)]

namespace WindEngine.Platforms.Android.Audio
{
    internal sealed class AndroidMicrophone : IMicrophoneCapture
    {
        private readonly AudioRecord recorder;
        private readonly short[] scratch = new short[4096];
        public int SampleRate => recorder.SampleRate;
        public AndroidMicrophone()
        {
            const int rate = 44100;
            int minimum = AudioRecord.GetMinBufferSize(rate, ChannelIn.Mono, Encoding.Pcm16bit);
            if (minimum <= 0) throw new IOException("No available mono PCM16 input.");
            recorder = new AudioRecord(AudioSource.Mic, rate, ChannelIn.Mono, Encoding.Pcm16bit, Math.Max(minimum, rate / 2 * sizeof(short)));
            try
            {
                if (recorder.State != State.Initialized) throw new IOException("Android microphone initialization failed.");
                recorder.StartRecording();
                if (recorder.RecordingState != RecordState.Recording) throw new IOException("Android microphone did not start.");
            }
            catch { recorder.Release(); recorder.Dispose(); throw; }
        }
        public int Read(Span<short> destination)
        {
            if (destination.IsEmpty) return 0;
            int read = recorder.Read(scratch, 0, Math.Min(destination.Length, scratch.Length), 1 /* AudioRecord.READ_NON_BLOCKING */);
            if (read < 0) throw new IOException($"Android microphone read failed ({read}).");
            scratch.AsSpan(0, read).CopyTo(destination);
            return read;
        }
        public void Dispose()
        {
            try { recorder.Stop(); }
            finally { recorder.Release(); recorder.Dispose(); }
        }
    }
}
