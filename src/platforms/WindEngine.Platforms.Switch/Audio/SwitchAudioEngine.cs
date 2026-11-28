using WindEngine;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Switch
{
    internal sealed unsafe class SwitchAudioEngine : IAudioDevice, IDisposable
    {
        private const int FramesPerBuffer = 960;
        private readonly PcmSourceSet sounds = new();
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
            diagnostics = SwitchNative.DiagnosticsEnabled() != 0;
            Check(Open(diagnostics ? 1 : 0), "open");
            try
            {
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

        public AudioFormat MixFormat => new(48000, 2);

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

        public void RegisterSource(IPcmSource source, AudioBus bus)
        {
            if (bus == AudioBus.Music)
            {
                music.RegisterSource(source);
            }
            else
            {
                sounds.Add(source);
            }
        }

        public void UnregisterSource(IPcmSource source, AudioBus bus)
        {
            if (bus == AudioBus.Music)
            {
                music.UnregisterSource(source);
            }
            else
            {
                sounds.Remove(source);
            }
        }

        public void WithAudioLock(AudioBus bus, Action action)
        {
            if (bus == AudioBus.Music)
            {
                music.WithLock(action);
            }
            else
            {
                sounds.WithLock(action);
            }
        }

        public bool TryWithAudioLock(AudioBus bus, Action action) => bus == AudioBus.Music ? music.TryWithLock(action) : sounds.TryWithLock(action);
        public void DiscardBufferedAudio(AudioBus bus)
        {
            if (bus == AudioBus.Music)
            {
                music.Discard();
            }
        }

        public void PumpAudio() => music.Pump();
        public void FlushAudio()
        {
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
            Stats(out ulong submitted, out ulong released, out ulong nonzero);
            Console.WriteLine($"[WIND-NX] audio.frames submitted={submitted} released={released} nonzero={nonzero}");
        }

        private void MixLoop()
        {
            try
            {
                while (!stopping)
                {
                    Check(Acquire(out int index, out short* samples), "acquire");
                    if (samples == null)
                    {
                        continue;
                    }

                    Span<short> output = new(samples, FramesPerBuffer * 2);
                    Array.Clear(mix);
                    if (active && !stopping)
                    {
                        music.MixInto(mix, FramesPerBuffer);
                        ReadOnlySpan<IPcmSource> snapshot = sounds.Snapshot;
                        for (int i = 0; i < snapshot.Length; i++)
                        {
                            snapshot[i].MixInto(mix, FramesPerBuffer);
                        }
                    }

                    limiter.ConvertToPcm16(mix, output, FramesPerBuffer);
                    Check(Submit(index), "submit");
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

        [DllImport("__Internal", EntryPoint = "wind_nx_audio_open")]
        private static extern uint Open(int diagnostics);
        [DllImport("__Internal", EntryPoint = "wind_nx_audio_acquire")]
        private static extern uint Acquire(out int index, out short* samples);
        [DllImport("__Internal", EntryPoint = "wind_nx_audio_submit")]
        private static extern uint Submit(int index);
        [DllImport("__Internal", EntryPoint = "wind_nx_audio_close")]
        private static extern void Close();
        [DllImport("__Internal", EntryPoint = "wind_nx_audio_stats")]
        private static extern void Stats(out ulong submitted, out ulong released, out ulong nonzero);
    }
}
