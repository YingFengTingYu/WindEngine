using WindEngine.Audio.Devices;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Switch.Audio
{
    internal sealed class SwitchMicrophone : IMicrophoneCapture
    {
        private readonly MicrophoneBuffer samples = new(48000);
        private readonly Thread worker;
        private volatile bool stopping;
        private volatile uint error;
        public int SampleRate { get; }

        public SwitchMicrophone()
        {
            Check(Open(out int rate));
            SampleRate = rate;
            try
            {
                worker = new Thread(Capture) { IsBackground = true, Name = "Switch microphone" };
                worker.Start();
            }
            catch { Close(); throw; }
        }
        private unsafe void Capture()
        {
            short* block = stackalloc short[1024];
            while (!stopping)
            {
                uint result = Receive(block, out int frames);
                if (result != 0) { error = result; break; }
                samples.Write(new ReadOnlySpan<short>(block, frames));
            }
        }
        private static void Check(uint result)
        {
            if (result != 0) throw new IOException($"Switch microphone service error 0x{result:x}.");
        }
        public int Read(Span<short> destination) { Check(error); return samples.Read(destination); }
        public void Dispose()
        {
            if (stopping) return;
            stopping = true;
            worker.Join();
            Close();
        }
        [DllImport("__Internal", EntryPoint = "wind_nx_microphone_open")] private static extern uint Open(out int rate);
        [DllImport("__Internal", EntryPoint = "wind_nx_microphone_read")] private static extern unsafe uint Receive(short* block, out int frames);
        [DllImport("__Internal", EntryPoint = "wind_nx_microphone_close")] private static extern void Close();
    }
}
