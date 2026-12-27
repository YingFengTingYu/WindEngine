using WindEngine.Audio.Devices;
namespace WindEngine.Platforms.BilibiliToy.Audio
{
    internal sealed class BrowserMicrophone(IBrowserBridge bridge, int rate) : IMicrophoneCapture
    {
        internal static async Task<IMicrophoneCapture> OpenAsync(IBrowserBridge bridge)
        {
            int rate = await bridge.OpenMicrophone();
            if (rate == -1) throw new UnauthorizedAccessException("The browser denied microphone access.");
            if (rate <= 0) throw new IOException("No available browser microphone.");
            return new BrowserMicrophone(bridge, rate);
        }

        public int SampleRate => rate;
        public unsafe int Read(Span<short> destination)
        {
            fixed (short* data = destination)
            {
                int n = bridge.ReadMicrophone((int)data, destination.Length);
                return n < 0 ? throw new IOException("Browser microphone disconnected.") : n;
            }
        }
        public void Dispose() => bridge.CloseMicrophone();
    }
}
