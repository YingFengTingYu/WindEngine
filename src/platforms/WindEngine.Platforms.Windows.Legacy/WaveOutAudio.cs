using System;
using System.Runtime.InteropServices;
using System.Threading;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Mixing;

namespace WindEngine.Platforms.Windows.Legacy
{
    // A single writer owns the queue. WinMM signals an event instead of calling
    // managed code while its internal device locks may still be held.
    internal sealed class WaveOutAudio : BufferedAudioDevice, IDisposable
    {
        // Three blocks span only 34.8 ms. Some WinMM devices returned the
        // whole queue in one event, starving the next write. Keep one spare.
        private const int Rate = 44100, Channels = 2, Frames = 512, Count = 4;
        private const int Samples = Frames * Channels;
        private const int CallbackEvent = 0x50000, Done = 1;
        private static readonly int HeaderSize = Marshal.SizeOf(typeof(Header));
        private readonly Header[] headers = new Header[Count];
        private readonly short[] pcm = new short[Samples * Count];
        private readonly float[] mix = new float[Samples];
        private readonly AudioOutputLimiter limiter = new(Rate);
        private readonly AutoResetEvent ready = new(false);
        private readonly BufferedPcmBus music;
        private readonly Thread writer;
        private GCHandle headerPin, pcmPin;
        private IntPtr handle;
        private int prepared;
        private volatile bool stopping;
        private volatile Exception failure;
        private long completed, nonSilent;

        public override AudioFormat MixFormat => new(Rate, Channels);
        protected override IMusicBus Music => music;
        internal long CompletedFrames => Interlocked.Read(ref completed);
        internal long NonSilentBlocks => Interlocked.Read(ref nonSilent);

        internal WaveOutAudio()
        {
            try
            {
                Format format = new()
                {
                    Tag = 1, Channels = Channels, SampleRate = Rate, BytesPerSecond = Rate * Channels * 2,
                    BlockAlign = Channels * 2, BitsPerSample = 16
                };
                Check(waveOutOpen(out var device, -1, ref format, ready.SafeWaitHandle.DangerousGetHandle(),
                    IntPtr.Zero, CallbackEvent), "waveOutOpen");
                handle = device;
                headerPin = GCHandle.Alloc(headers, GCHandleType.Pinned);
                pcmPin = GCHandle.Alloc(pcm, GCHandleType.Pinned);
                for (int i = 0; i < Count; i++)
                {
                    headers[i].Data = Offset(pcmPin, i * Samples * 2);
                    headers[i].Length = Samples * 2;
                    Check(waveOutPrepareHeader(handle, Address(i), HeaderSize), "waveOutPrepareHeader");
                    prepared++;
                }
                music = new BufferedPcmBus(MixFormat, Frames, Rate / 8, Rate / 4 + Frames, true);
                var thread = new Thread(Write) { Name = "WindEngine waveOut", IsBackground = true };
                thread.Start();
                writer = thread;
            }
            catch (Exception error) { throw DisposalBatch.Preserve(error, Dispose); }
        }

        private static IntPtr Offset(GCHandle pin, int bytes) => new(unchecked(pin.AddrOfPinnedObject().ToInt64() + bytes));
        private IntPtr Address(int i) => Offset(headerPin, i * HeaderSize);

        private static void Check(int code, string api)
        {
            if (code != 0) throw new InvalidOperationException(api + " failed with MMRESULT " + code);
        }

        private void Write()
        {
            try
            {
                for (int i = 0; i < Count && !stopping; i++) Submit(i);
                int next = 0;
                while (!stopping)
                {
                    ready.WaitOne();
                    // Several buffers can complete before the thread gets scheduled.
                    while (!stopping && (Thread.VolatileRead(ref headers[next].Flags) & Done) != 0)
                    {
                        Interlocked.Add(ref completed, Frames);
                        for (int s = next * Samples; s < (next + 1) * Samples; s++)
                        {
                            if (pcm[s] == 0) continue;
                            Interlocked.Increment(ref nonSilent);
                            break;
                        }
                        Submit(next);
                        next = (next + 1) % Count;
                    }
                }
            }
            catch (Exception error) { failure = error; }
        }

        private void Submit(int index)
        {
            Array.Clear(mix, 0, Samples);
            MixInto(mix, Frames);
            limiter.ConvertToPcm16(mix, new Span<short>(pcm, index * Samples, Samples), Frames);
            Check(waveOutWrite(handle, Address(index), HeaderSize), "waveOutWrite");
        }

        internal void CheckOutput()
        {
            if (failure != null) throw new InvalidOperationException("Audio output stopped.", failure);
        }

        public void Dispose()
        {
            if (stopping) return;
            stopping = true;
            ready.Set();
            writer?.Join();
            var cleanup = new DisposalBatch();
            cleanup.Dispose(music);
            if (handle != IntPtr.Zero)
            {
                cleanup.Run(() => Check(waveOutReset(handle), "waveOutReset"));
                for (int i = 0; i < prepared; i++)
                    cleanup.Run(() => Check(waveOutUnprepareHeader(handle, Address(i), HeaderSize), "waveOutUnprepareHeader"));
                // Never unpin a buffer while WinMM still owns the device.
                Check(waveOutClose(handle), "waveOutClose");
                handle = IntPtr.Zero;
            }
            if (pcmPin.IsAllocated) pcmPin.Free();
            if (headerPin.IsAllocated) headerPin.Free();
            ready.Close();
            cleanup.ThrowIfFailed();
        }

        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        private struct Format
        {
            public ushort Tag, Channels;
            public uint SampleRate, BytesPerSecond;
            public ushort BlockAlign, BitsPerSample, ExtraBytes;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Header
        {
            public IntPtr Data;
            public int Length, Recorded;
            public IntPtr User;
            public int Flags, Loops;
            public IntPtr Next, Reserved;
        }

        [DllImport("winmm.dll")]
        private static extern int waveOutOpen(out IntPtr handle, int id, ref Format format, IntPtr callback, IntPtr instance, int flags);
        [DllImport("winmm.dll")]
        private static extern int waveOutPrepareHeader(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")]
        private static extern int waveOutWrite(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")]
        private static extern int waveOutReset(IntPtr handle);
        [DllImport("winmm.dll")]
        private static extern int waveOutUnprepareHeader(IntPtr handle, IntPtr header, int size);
        [DllImport("winmm.dll")]
        private static extern int waveOutClose(IntPtr handle);
    }
}
