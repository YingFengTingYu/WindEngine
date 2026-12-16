using System;
using System.IO;
using System.Threading.Tasks;
using WindEngine.Audio.Devices;
using XnaMicrophone = Microsoft.Xna.Framework.Audio.Microphone;
using Microsoft.Xna.Framework.Audio;

namespace WindEngine.Platforms.WP7
{
    internal sealed class PhoneMicrophone : IMicrophoneCapture
    {
        private readonly XnaMicrophone device;
        private readonly byte[] input;
        private readonly short[] samples;
        private readonly MicrophoneBuffer queue;
        private bool closed;

        internal static Task<IMicrophoneCapture> OpenAsync()
        {
            var mic = XnaMicrophone.Default;
            if (mic == null) throw new IOException("No phone microphone is available.");
            if (mic.State == MicrophoneState.Started) throw new InvalidOperationException("Microphone already in use.");
            return Task.FromResult<IMicrophoneCapture>(new PhoneMicrophone(mic));
        }

        private PhoneMicrophone(XnaMicrophone device)
        {
            this.device = device;
            SampleRate = device.SampleRate;
            input = new byte[device.GetSampleSizeInBytes(device.BufferDuration)];
            samples = new short[input.Length / 2];
            queue = new MicrophoneBuffer(Math.Max(SampleRate, samples.Length * 2));
            device.BufferReady += Capture;
            try { device.Start(); }
            catch { device.BufferReady -= Capture; throw; }
        }

        public int SampleRate { get; }
        public int Read(Span<short> destination) => queue.Read(destination);

        private void Capture(object sender, EventArgs args)
        {
            lock (input)
            {
                if (closed) return;
                int count = device.GetData(input) / 2;
                if (count == 0) return;
                System.Buffer.BlockCopy(input, 0, samples, 0, count * 2);
                queue.Write(new ReadOnlySpan<short>(samples, 0, count));
            }
        }

        public void Dispose()
        {
            lock (input)
            {
                if (closed) return;
                closed = true;
            }
            device.BufferReady -= Capture;
            device.Stop();
        }
    }
}
