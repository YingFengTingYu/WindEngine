using WindEngine.Audio.Devices;
using WindEngine.Audio.Mixing;
using static Libnx.Nx;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Switch.Homebrew.Audio
{
    internal sealed unsafe class SwitchAudioEngine : BufferedAudioDevice, IDisposable
    {
        private const int FramesPerBuffer = 960;
        protected override IMusicBus Music => music;
        private readonly BufferedPcmBus music;
        private readonly AudioOutputLimiter limiter = new(48000);
        private readonly float[] mix = new float[FramesPerBuffer * 2];
        private readonly Thread worker;
        private volatile bool stopping;
        private volatile bool active = true;
        private Exception workerError;
        private bool disposed;
        private readonly bool diagnostics;
        private SwitchAudioEngine()
        {
            diagnostics = SwitchNative.Diagnostics;
            Check(audoutInitialize(), "initialize");
            try
            {
                Open();
                music = new BufferedPcmBus(MixFormat, FramesPerBuffer, FramesPerBuffer * 6, FramesPerBuffer * 12, true);
                worker = new Thread(MixLoop)
                {
                    IsBackground = true,
                    Name = "libnx audio output"
                };
                worker.Start();
            }
            catch
            {
                music?.Dispose();
                Close();
                throw;
            }
        }

        internal static SwitchAudioEngine TryCreate()
        {
            try
            {
                SwitchAudioEngine engine = new();
                Console.WriteLine("[WIND-NX] audio.ready=48000 stereo pcm16");
                return engine;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine("[WIND-NX] audio.disabled=" + exception);
                return null;
            }
        }

        public override AudioFormat MixFormat => new(48000, 2);

        internal void SetActive(bool value)
        {
            if (active == value)
            {
                return;
            }

            active = value;
            if (diagnostics)
            {
                Console.WriteLine("[WIND-NX] audio.active=" + value);
                LogStats();
            }
        }

        internal void CheckHealth()
        {
            Exception error = Volatile.Read(ref workerError);
            if (error != null)
            {
                throw new IOException("libnx audio output failed.", error);
            }
        }

        internal void LogStats()
        {
            long submitted = Volatile.Read(ref submittedFrames);
            long released = Volatile.Read(ref releasedFrames);
            long nonzero = Volatile.Read(ref nonzeroFrames);
            Console.WriteLine($"[WIND-NX] audio.frames submitted={submitted} released={released} nonzero={nonzero}");
        }

        private void MixLoop()
        {
            try
            {
                while (!stopping)
                {
                    Libnx.AudioOutBuffer* buffer = null;
                    uint count;
                    uint result = audoutWaitPlayFinish(&buffer, &count, 20_000_000);
                    if (result == KERNELRESULT(KernelError_TimedOut)) continue;
                    Check(result, "acquire");
                    if (count == 0 || buffer == null) continue;
                    if ((ulong)(buffer - buffers) >= BufferCount) throw new IOException("Unexpected audout buffer.");
                    Interlocked.Add(ref releasedFrames, FramesPerBuffer);
                    Span<short> output = new(buffer->buffer, FramesPerBuffer * 2);
                    Array.Clear(mix);
                    if (active && !stopping)
                    {
                        MixInto(mix, FramesPerBuffer);
                    }

                    limiter.ConvertToPcm16(mix, output, FramesPerBuffer);
                    if (output.ContainsAnyExcept((short)0)) Interlocked.Add(ref nonzeroFrames, FramesPerBuffer);
                    Submit(buffer);
                }
            }
            catch (Exception exception)
            {
                Volatile.Write(ref workerError, exception);
                Console.Error.WriteLine("[WIND-NX] audio.worker.error=" + exception);
            }
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            stopping = true;
            worker.Join(); // Acquire has a bounded 20 ms wait; no buffer is freed before this joins.
            music.Dispose();
            LogStats();
            Close();
        }

        private static void Check(uint result, string operation)
        {
            if (result != 0)
            {
                throw new IOException($"audout {operation} returned 0x{result:X8}.");
            }
        }

        private const int BufferCount = 3;
        private Libnx.AudioOutBuffer* buffers;
        private long submittedFrames, releasedFrames, nonzeroFrames;

        private void Open()
        {
            if (audoutGetSampleRate() != 48000 || audoutGetChannelCount() != 2 ||
                audoutGetPcmFormat() != Libnx.PcmFormat.PcmFormat_Int16)
                throw new IOException("Expected 48 kHz stereo PCM16 from audout.");

            // Both the descriptors and the page-aligned PCM storage are retained by Horizon.
            buffers = (Libnx.AudioOutBuffer*)NativeMemory.AllocZeroed(BufferCount, (nuint)sizeof(Libnx.AudioOutBuffer));
            for (int i = 0; i < BufferCount; i++)
            {
                var buffer = buffers + i;
                buffer->buffer = NativeMemory.AlignedAlloc(0x1000, 0x1000);
                buffer->buffer_size = 0x1000;
                buffer->data_size = FramesPerBuffer * 2 * sizeof(short);
                NativeMemory.Clear(buffer->buffer, 0x1000);
                Submit(buffer);
            }
            Check(audoutStartAudioOut(), "start");
        }

        private void Submit(Libnx.AudioOutBuffer* buffer)
        {
            armDCacheFlush(buffer->buffer, (nuint)buffer->buffer_size);
            Check(audoutAppendAudioOutBuffer(buffer), "submit");
            Interlocked.Add(ref submittedFrames, FramesPerBuffer);
        }

        private void Close()
        {
            audoutStopAudioOut();
            audoutExit();
            if (buffers == null) return;
            for (int i = 0; i < BufferCount; i++) NativeMemory.AlignedFree(buffers[i].buffer);
            NativeMemory.Free(buffers);
            buffers = null;
        }
    }
}
