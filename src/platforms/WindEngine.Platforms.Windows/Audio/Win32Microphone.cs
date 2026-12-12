using WindEngine.Audio.Devices;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Windows.Audio
{
    // WinMM's event-based input is also available on Windows XP.
    internal sealed unsafe class Win32Microphone : IMicrophoneCapture
    {
        private const int BufferCount = 4;
        private const int BlockSamples = 1024;
        private readonly AutoResetEvent ready = new(false);
        private readonly MicrophoneBuffer samples = new(48000);
        private Thread worker;
        private nint device;
        private Header* headers;
        private int prepared;
        private volatile bool stopping;
        private volatile int error;
        public int SampleRate { get; private set; }

        public Win32Microphone()
        {
            try
            {
                int result = 0;
                foreach (int rate in new[] { 48000, 44100, 22050 })
                {
                    var format = new Format { Tag = 1, Channels = 1, Rate = rate, Average = rate * 2, Align = 2, Bits = 16 };
                    result = waveInOpen(out device, uint.MaxValue, ref format, ready.SafeWaitHandle.DangerousGetHandle(), 0, 0x50000);
                    if (result == 0) { SampleRate = rate; break; }
                    if (result != 32) break; // WAVERR_BADFORMAT
                }
                Check(result);
                headers = (Header*)NativeMemory.AllocZeroed(BufferCount, (nuint)sizeof(Header));
                for (int i = 0; i < BufferCount; i++)
                {
                    headers[i].Data = (short*)NativeMemory.Alloc(BlockSamples, sizeof(short));
                    headers[i].Length = BlockSamples * sizeof(short);
                    Check(waveInPrepareHeader(device, headers + i, (uint)sizeof(Header)));
                    prepared++;
                    Check(waveInAddBuffer(device, headers + i, (uint)sizeof(Header)));
                }
                Check(waveInStart(device));
                worker = new Thread(Capture) { IsBackground = true, Name = "WindEngine microphone" };
                worker.Start();
            }
            catch { Dispose(); throw; }
        }

        private static void Check(int result)
        {
            if (result == 4) throw new InvalidOperationException("The recording device is busy.");
            if (result != 0) throw new IOException($"WinMM microphone error {result}.");
        }

        private void Capture()
        {
            int index = 0;
            while (true)
            {
                ready.WaitOne();
                while (!stopping && (Volatile.Read(ref headers[index].Flags) & 1) != 0)
                {
                    Header* h = headers + index;
                    samples.Write(new ReadOnlySpan<short>(h->Data, (int)(h->Recorded / 2)));
                    h->Recorded = 0;
                    int status = waveInAddBuffer(device, h, (uint)sizeof(Header));
                    if (status != 0) { error = status; return; }
                    index = (index + 1) % BufferCount;
                }
                if (stopping) return;
            }
        }

        public int Read(Span<short> destination)
        {
            Check(error);
            return samples.Read(destination);
        }

        public void Dispose()
        {
            if (stopping) return;
            stopping = true;
            ready.Set();
            if (worker?.IsAlive == true) worker.Join();
            if (device != 0)
            {
                waveInReset(device);
                for (int i = 0; i < prepared; i++) waveInUnprepareHeader(device, headers + i, (uint)sizeof(Header));
                waveInClose(device);
            }
            if (headers != null)
            {
                for (int i = 0; i < BufferCount; i++) NativeMemory.Free(headers[i].Data);
                NativeMemory.Free(headers);
            }
            ready.Dispose();
        }

        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        private struct Format { public ushort Tag, Channels; public int Rate, Average; public ushort Align, Bits, Extra; }

        [StructLayout(LayoutKind.Sequential)]
        private struct Header
        {
            public short* Data;
            public uint Length, Recorded;
            public nuint User;
            public uint Flags, Loops;
            public nint Next;
            public nuint Reserved;
        }

        [DllImport("winmm.dll")] private static extern int waveInOpen(out nint device, uint id, ref Format format, nint callback, nuint instance, uint flags);
        [DllImport("winmm.dll")] private static extern int waveInPrepareHeader(nint device, Header* header, uint size);
        [DllImport("winmm.dll")] private static extern int waveInUnprepareHeader(nint device, Header* header, uint size);
        [DllImport("winmm.dll")] private static extern int waveInAddBuffer(nint device, Header* header, uint size);
        [DllImport("winmm.dll")] private static extern int waveInStart(nint device);
        [DllImport("winmm.dll")] private static extern int waveInReset(nint device);
        [DllImport("winmm.dll")] private static extern int waveInClose(nint device);
    }
}
