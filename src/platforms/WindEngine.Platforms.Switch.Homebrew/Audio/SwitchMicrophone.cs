using static Libnx.Nx;
using WindEngine.Audio.Devices;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Switch.Homebrew.Audio
{
    internal sealed unsafe class SwitchMicrophone : IMicrophoneCapture
    {
        private readonly MicrophoneBuffer samples = new(48000);
        private readonly Thread worker;
        private volatile bool stopping;
        private volatile uint error;
        public int SampleRate { get; }

        public SwitchMicrophone()
        {
            if (Interlocked.Exchange(ref inUse, 1) != 0) throw new IOException("Microphone already active.");
            try
            {
                Check(audinInitialize());
                initialized = true;
                SampleRate = (int)audinGetSampleRate();
                channels = (int)audinGetChannelCount();
                if (audinGetPcmFormat() != Libnx.PcmFormat.PcmFormat_Int16 || SampleRate <= 0 || channels is not (1 or 2))
                    throw new IOException("Expected mono or stereo PCM16 from audin.");

                buffers = (Libnx.AudioInBuffer*)NativeMemory.AllocZeroed(BufferCount, (nuint)sizeof(Libnx.AudioInBuffer));
                for (int i = 0; i < BufferCount; i++)
                {
                    var buffer = buffers + i;
                    buffer->buffer = NativeMemory.AlignedAlloc(0x1000, 0x1000);
                    buffer->buffer_size = 0x1000;
                    buffer->data_size = (ulong)(1024 * channels * sizeof(short));
                    NativeMemory.Clear(buffer->buffer, 0x1000);
                    armDCacheFlush(buffer->buffer, 0x1000);
                    Check(audinAppendAudioInBuffer(buffer));
                }
                Check(audinStartAudioIn());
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
                Libnx.AudioInBuffer* buffer = null;
                uint count;
                uint result = audinWaitCaptureFinish(&buffer, &count, 50_000_000);
                if (result == KERNELRESULT(KernelError_TimedOut)) continue;
                if (result != 0) { error = result; break; }
                if (count == 0 || buffer == null) continue;
                armDCacheFlush(buffer->buffer, (nuint)buffer->buffer_size);
                short* pcm = (short*)buffer->buffer;
                for (int i = 0; i < 1024; ++i)
                    block[i] = channels == 1 ? pcm[i] : (short)((pcm[2 * i] + pcm[2 * i + 1]) / 2);
                result = audinAppendAudioInBuffer(buffer);
                if (result != 0) { error = result; break; }
                samples.Write(new ReadOnlySpan<short>(block, 1024));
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

        private const int BufferCount = 3;
        private static int inUse;
        private Libnx.AudioInBuffer* buffers;
        private readonly int channels;
        private readonly bool initialized;

        private void Close()
        {
            if (initialized)
            {
                audinStopAudioIn();
                audinExit();
            }
            if (buffers != null)
            {
                for (int i = 0; i < BufferCount; i++) NativeMemory.AlignedFree(buffers[i].buffer);
                NativeMemory.Free(buffers);
                buffers = null;
            }
            Volatile.Write(ref inUse, 0);
        }
    }
}
