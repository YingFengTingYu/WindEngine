namespace WindEngine.Platforms.Windows
{
    using WindEngine;
    using System;
    using System.Runtime.InteropServices;

    internal unsafe sealed class Win32AudioEngine : IAudioDevice, IDisposable
    {
        public const int SampleRate = 44100;
        public const int Channels = 2;
        private const int BufferCount = 3;
        private const int FramesPerBuffer = 512;
        private const int SamplesPerBuffer = FramesPerBuffer * Channels;
        private const int BytesPerBuffer = SamplesPerBuffer * sizeof(short);
        private const int WaveMapper = -1;
        private const int WaveFormatPcm = 1;
        private const int MmWomDone = 0x3BD;
        private const int CallbackFunction = 0x00030000;
        private readonly PcmSourceSet sounds = new();
        private readonly BufferedPcmBus musicBus;
        private readonly AudioOutputLimiter limiter;
        private readonly WaveOutProc callback;
        private readonly IntPtr[] buffers = new IntPtr[BufferCount];
        private readonly IntPtr[] headers = new IntPtr[BufferCount];
        private readonly float[] mixBuffer = new float[SamplesPerBuffer];
        private readonly WasapiAudioOutput wasapiOutput;
        private readonly int outputSampleRate;
        private IntPtr waveOut;
        private bool disposed;
        public Win32AudioEngine(bool supportsThreads = true, bool lowLatency = false)
        {
            if (supportsThreads && WasapiAudioOutput.TryCreate(FillAudio, lowLatency, out this.wasapiOutput))
            {
                this.outputSampleRate = this.wasapiOutput.SampleRate;
            }
            else
            {
                this.outputSampleRate = SampleRate;
            }

            AudioFormat mixFormat = new(this.outputSampleRate, Channels);
            int musicTargetFrames = Math.Max(FramesPerBuffer * 4, this.outputSampleRate / 8);
            this.musicBus = new BufferedPcmBus(mixFormat, FramesPerBuffer, musicTargetFrames, musicTargetFrames * 2 + FramesPerBuffer, supportsThreads);
            this.limiter = new AudioOutputLimiter(this.outputSampleRate);
            this.callback = WaveOutCallback;
            if (this.wasapiOutput != null)
            {
                this.wasapiOutput.Start();
                return;
            }

            try
            {
                OpenWaveOut();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private void OpenWaveOut()
        {
            WaveFormatEx format = new()
            {
                FormatTag = WaveFormatPcm,
                Channels = Channels,
                SamplesPerSec = SampleRate,
                AvgBytesPerSec = SampleRate * Channels * sizeof(short),
                BlockAlign = Channels * sizeof(short),
                BitsPerSample = 16,
                Size = 0
            };
            int result = Win32AudioNative.waveOutOpen(out this.waveOut, WaveMapper, ref format, this.callback, IntPtr.Zero, CallbackFunction);
            if (result != 0)
            {
                throw new InvalidOperationException("waveOutOpen failed: " + result);
            }

            for (int i = 0; i < BufferCount; i++)
            {
                this.buffers[i] = Marshal.AllocHGlobal(BytesPerBuffer);
                this.headers[i] = Marshal.AllocHGlobal(Marshal.SizeOf<WaveHdr>());
                WaveHdr header = new()
                {
                    Data = this.buffers[i],
                    BufferLength = BytesPerBuffer,
                    Flags = 0
                };
                Marshal.StructureToPtr(header, this.headers[i], false);
                Win32AudioNative.waveOutPrepareHeader(this.waveOut, this.headers[i], Marshal.SizeOf<WaveHdr>());
                SubmitBuffer(this.headers[i]);
            }
        }

        public AudioFormat MixFormat => new(this.outputSampleRate, Channels);

        public void RegisterSource(IPcmSource source, AudioBus bus)
        {
            if (bus == AudioBus.Music)
            {
                this.musicBus.RegisterSource(source);
            }
            else
            {
                this.sounds.Add(source);
            }
        }

        public void UnregisterSource(IPcmSource source, AudioBus bus)
        {
            if (bus == AudioBus.Music)
            {
                this.musicBus.UnregisterSource(source);
            }
            else
            {
                this.sounds.Remove(source);
            }
        }

        public void WithAudioLock(AudioBus bus, Action action)
        {
            if (bus == AudioBus.Music)
            {
                this.musicBus.WithLock(action);
            }
            else
            {
                this.sounds.WithLock(action);
            }
        }

        public bool TryWithAudioLock(AudioBus bus, Action action)
        {
            return bus == AudioBus.Music ? this.musicBus.TryWithLock(action) : this.sounds.TryWithLock(action);
        }

        public void DiscardBufferedAudio(AudioBus bus)
        {
            if (bus == AudioBus.Music)
            {
                this.musicBus.Discard();
            }
        }

        public void PumpAudio()
        {
            this.musicBus.Pump();
        }

        public void FlushAudio()
        {
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            this.wasapiOutput?.Dispose();
            if (this.waveOut != IntPtr.Zero)
            {
                Win32AudioNative.waveOutReset(this.waveOut);
                for (int i = 0; i < BufferCount; i++)
                {
                    if (this.headers[i] != IntPtr.Zero)
                    {
                        Win32AudioNative.waveOutUnprepareHeader(this.waveOut, this.headers[i], Marshal.SizeOf<WaveHdr>());
                        Marshal.FreeHGlobal(this.headers[i]);
                        this.headers[i] = IntPtr.Zero;
                    }

                    if (this.buffers[i] != IntPtr.Zero)
                    {
                        Marshal.FreeHGlobal(this.buffers[i]);
                        this.buffers[i] = IntPtr.Zero;
                    }
                }

                Win32AudioNative.waveOutClose(this.waveOut);
                this.waveOut = IntPtr.Zero;
            }

            this.musicBus.Dispose();
        }

        private void WaveOutCallback(IntPtr hwo, uint message, IntPtr instance, IntPtr param1, IntPtr param2)
        {
            if (message == MmWomDone && !this.disposed && param1 != IntPtr.Zero)
            {
                SubmitBuffer(param1);
            }
        }

        private void SubmitBuffer(IntPtr headerPtr)
        {
            if (this.disposed || this.waveOut == IntPtr.Zero)
            {
                return;
            }

            WaveHdr header = Marshal.PtrToStructure<WaveHdr>(headerPtr);
            FillAudio(header.Data, SamplesPerBuffer);
            Marshal.StructureToPtr(header, headerPtr, false);
            Win32AudioNative.waveOutWrite(this.waveOut, headerPtr, Marshal.SizeOf<WaveHdr>());
        }

        private void FillAudio(IntPtr buffer, int sampleCount)
        {
            Span<short> output = new(buffer.ToPointer(), sampleCount);
            if (this.disposed)
            {
                output.Clear();
                return;
            }

            int outputSampleOffset = 0;
            while (outputSampleOffset < sampleCount)
            {
                int blockSampleCount = Math.Min(this.mixBuffer.Length, sampleCount - outputSampleOffset);
                blockSampleCount -= blockSampleCount % Channels;
                if (blockSampleCount <= 0)
                {
                    output[outputSampleOffset..].Clear();
                    break;
                }

                Array.Clear(this.mixBuffer, 0, blockSampleCount);
                int frameCount = blockSampleCount / Channels;
                this.musicBus.MixInto(this.mixBuffer, frameCount);
                ReadOnlySpan<IPcmSource> soundSnapshot = this.sounds.Snapshot;
                for (int i = 0; i < soundSnapshot.Length; i++)
                {
                    soundSnapshot[i].MixInto(this.mixBuffer, frameCount);
                }

                this.limiter.ConvertToPcm16(this.mixBuffer.AsSpan(0, blockSampleCount), output.Slice(outputSampleOffset, blockSampleCount), frameCount);
                outputSampleOffset += blockSampleCount;
            }
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void WaveOutProc(IntPtr hwo, uint uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2);
        [StructLayout(LayoutKind.Sequential)]
        private struct WaveFormatEx
        {
            public ushort FormatTag;
            public ushort Channels;
            public uint SamplesPerSec;
            public uint AvgBytesPerSec;
            public ushort BlockAlign;
            public ushort BitsPerSample;
            public ushort Size;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WaveHdr
        {
            public IntPtr Data;
            public int BufferLength;
            public int BytesRecorded;
            public IntPtr User;
            public int Flags;
            public int Loops;
            public IntPtr Next;
            public IntPtr Reserved;
        }

        private static class Win32AudioNative
        {
            [DllImport("winmm.dll")]
            public static extern int waveOutOpen(out IntPtr hWaveOut, int uDeviceID, ref WaveFormatEx lpFormat, WaveOutProc dwCallback, IntPtr dwInstance, int dwFlags);
            [DllImport("winmm.dll")]
            public static extern int waveOutPrepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, int uSize);
            [DllImport("winmm.dll")]
            public static extern int waveOutUnprepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, int uSize);
            [DllImport("winmm.dll")]
            public static extern int waveOutWrite(IntPtr hWaveOut, IntPtr lpWaveOutHdr, int uSize);
            [DllImport("winmm.dll")]
            public static extern int waveOutReset(IntPtr hWaveOut);
            [DllImport("winmm.dll")]
            public static extern int waveOutClose(IntPtr hWaveOut);
        }
    }
}
