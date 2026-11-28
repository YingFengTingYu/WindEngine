using System;
using System.Collections.Generic;
using System.Threading;

namespace WindEngine
{
    /// <summary>
    /// Publishes immutable source snapshots so realtime callbacks never wait on a lock.
    /// </summary>
    public sealed class PcmSourceSet
    {
        private readonly object sync = new();
        private readonly List<IPcmSource> mutableSources = [];
        private IPcmSource[] sources = [];
        public ReadOnlySpan<IPcmSource> Snapshot => Volatile.Read(ref this.sources);

        public void Add(IPcmSource source)
        {
            ArgumentNullException.ThrowIfNull(source);
            lock (this.sync)
            {
                this.mutableSources.Add(source);
                PublishSnapshot();
            }
        }

        public void Remove(IPcmSource source)
        {
            lock (this.sync)
            {
                if (this.mutableSources.Remove(source))
                {
                    PublishSnapshot();
                }
            }
        }

        public void WithLock(Action action)
        {
            lock (this.sync)
            {
                action();
            }
        }

        public bool TryWithLock(Action action)
        {
            if (!Monitor.TryEnter(this.sync))
            {
                return false;
            }

            try
            {
                action();
                return true;
            }
            finally
            {
                Monitor.Exit(this.sync);
            }
        }

        private void PublishSnapshot()
        {
            Volatile.Write(ref this.sources, this.mutableSources.ToArray());
        }
    }

    /// <summary>
    /// Renders streaming sources ahead into a fixed SPSC Float32 ring buffer.
    /// </summary>
    public sealed class BufferedPcmBus : IDisposable
    {
        private readonly AudioFormat format;
        private readonly int blockFrames;
        private readonly int targetQueuedFrames;
        private readonly object sourceSync = new();
        private readonly List<IPcmSource> sources = [];
        private readonly float[] renderBuffer;
        private readonly float[] ringBuffer;
        private readonly AutoResetEvent renderSignal;
        private readonly Thread renderThread;
        private long readSamplePosition;
        private long writeSamplePosition;
        private long discardVersion;
        private volatile bool renderDeferredAfterDiscard;
        private volatile bool disposed;
        public BufferedPcmBus(AudioFormat format, int blockFrames, int targetQueuedFrames, int maxQueuedFrames, bool useBackgroundThread)
        {
            if (blockFrames <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(blockFrames));
            }

            if (targetQueuedFrames < blockFrames)
            {
                throw new ArgumentOutOfRangeException(nameof(targetQueuedFrames));
            }

            if (maxQueuedFrames < targetQueuedFrames + blockFrames)
            {
                throw new ArgumentOutOfRangeException(nameof(maxQueuedFrames));
            }

            this.format = format;
            this.blockFrames = blockFrames;
            this.targetQueuedFrames = targetQueuedFrames;
            this.renderBuffer = new float[format.GetSampleCount(blockFrames)];
            this.ringBuffer = new float[format.GetSampleCount(maxQueuedFrames)];
            if (useBackgroundThread)
            {
                this.renderSignal = new AutoResetEvent(false);
                this.renderThread = new Thread(RenderThreadProc)
                {
                    IsBackground = true,
                    Name = "WindEngine music decoder"
                };
                TryRaiseThreadPriority(this.renderThread);
                this.renderThread.Start();
            }
        }

        public void RegisterSource(IPcmSource source)
        {
            ArgumentNullException.ThrowIfNull(source);
            lock (this.sourceSync)
            {
                this.sources.Add(source);
            }

            WakeRenderer();
        }

        public void UnregisterSource(IPcmSource source)
        {
            lock (this.sourceSync)
            {
                if (this.sources.Remove(source))
                {
                    DeferAndDiscardCore();
                }
            }

            WakeRenderer();
        }

        public void WithLock(Action action)
        {
            try
            {
                lock (this.sourceSync)
                {
                    action();
                }
            }
            finally
            {
                WakeRenderer();
            }
        }

        public bool TryWithLock(Action action)
        {
            if (!Monitor.TryEnter(this.sourceSync))
            {
                return false;
            }

            try
            {
                action();
                return true;
            }
            finally
            {
                Monitor.Exit(this.sourceSync);
                WakeRenderer();
            }
        }

        public void Discard()
        {
            lock (this.sourceSync)
            {
                DeferAndDiscardCore();
            }

            WakeRenderer();
        }

        public void Pump()
        {
            if (this.renderThread == null || this.renderDeferredAfterDiscard)
            {
                lock (this.sourceSync)
                {
                    // Prime the new song before returning to potentially expensive game work.
                    // The same lock serializes this producer with the background decoder.
                    this.renderDeferredAfterDiscard = false;
                    try
                    {
                        FillToTarget(this.targetQueuedFrames);
                    }
                    catch (Exception ex) when (this.renderThread != null)
                    {
                        // Preserve the background decoder's error handling while priming here.
                        Debug.Log(DebugType.Error, $"Music decoder failed: {ex.Message}");
                    }
                }
            }

            WakeRenderer();
        }

        public void MixInto(float[] destination, int frameCount)
        {
            int requestedSamples = Math.Min(this.format.GetSampleCount(frameCount), destination.Length);
            long version = Volatile.Read(ref this.discardVersion);
            long read = Volatile.Read(ref this.readSamplePosition);
            long write = Volatile.Read(ref this.writeSamplePosition);
            int availableSamples = checked((int)Math.Min(write - read, requestedSamples));
            int sourceIndex = (int)(read % this.ringBuffer.Length);
            int firstCount = Math.Min(availableSamples, this.ringBuffer.Length - sourceIndex);
            for (int i = 0; i < firstCount; i++)
            {
                destination[i] += this.ringBuffer[sourceIndex + i];
            }

            for (int i = firstCount; i < availableSamples; i++)
            {
                destination[i] += this.ringBuffer[i - firstCount];
            }

            if (version != Volatile.Read(ref this.discardVersion) || Interlocked.CompareExchange(ref this.readSamplePosition, read + availableSamples, read) != read)
            {
                for (int i = 0; i < firstCount; i++)
                {
                    destination[i] -= this.ringBuffer[sourceIndex + i];
                }

                for (int i = firstCount; i < availableSamples; i++)
                {
                    destination[i] -= this.ringBuffer[i - firstCount];
                }

                WakeRenderer();
                return;
            }

            if (!this.renderDeferredAfterDiscard && (availableSamples < requestedSamples || QueuedFrames < this.targetQueuedFrames))
            {
                WakeRenderer();
            }
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            WakeRenderer();
            if (this.renderThread != null && this.renderThread.IsAlive && Environment.CurrentManagedThreadId != this.renderThread.ManagedThreadId)
            {
                _ = this.renderThread.Join(500);
            }

            if (this.renderThread == null || !this.renderThread.IsAlive)
            {
                this.renderSignal?.Dispose();
            }
        }

        private int QueuedFrames
        {
            get
            {
                long samples = Volatile.Read(ref this.writeSamplePosition) - Volatile.Read(ref this.readSamplePosition);
                return checked((int)Math.Max(0, samples / this.format.ChannelCount));
            }
        }

        private void RenderThreadProc()
        {
            while (!this.disposed)
            {
                try
                {
                    FillToTarget();
                }
                catch (Exception ex)
                {
                    Debug.Log(DebugType.Error, $"Music decoder failed: {ex.Message}");
                }

                if (!this.disposed)
                {
                    _ = this.renderSignal!.WaitOne(10);
                }
            }
        }

        private void FillToTarget(int maxFrames = int.MaxValue)
        {
            while (!this.disposed && maxFrames > 0 && !this.renderDeferredAfterDiscard && QueuedFrames < this.targetQueuedFrames)
            {
                lock (this.sourceSync)
                {
                    if (this.disposed || this.renderDeferredAfterDiscard)
                    {
                        return;
                    }

                    int queuedFrames = QueuedFrames;
                    int freeFrames = this.ringBuffer.Length / this.format.ChannelCount - queuedFrames;
                    int frameCount = Math.Min(Math.Min(this.blockFrames, maxFrames), Math.Min(this.targetQueuedFrames - queuedFrames, freeFrames));
                    if (frameCount <= 0)
                    {
                        return;
                    }

                    int sampleCount = this.format.GetSampleCount(frameCount);
                    Array.Clear(this.renderBuffer, 0, sampleCount);
                    bool hasActiveSource = false;
                    for (int i = 0; i < this.sources.Count; i++)
                    {
                        IPcmSource source = this.sources[i];
                        if (source.IsActive)
                        {
                            hasActiveSource = true;
                            source.MixInto(this.renderBuffer, frameCount);
                        }
                    }

                    if (!hasActiveSource)
                    {
                        return;
                    }

                    WriteSamples(this.renderBuffer, sampleCount);
                    maxFrames -= frameCount;
                }
            }
        }

        private void WriteSamples(float[] samples, int sampleCount)
        {
            long write = Volatile.Read(ref this.writeSamplePosition);
            int destinationIndex = (int)(write % this.ringBuffer.Length);
            int firstCount = Math.Min(sampleCount, this.ringBuffer.Length - destinationIndex);
            Array.Copy(samples, 0, this.ringBuffer, destinationIndex, firstCount);
            if (firstCount < sampleCount)
            {
                Array.Copy(samples, firstCount, this.ringBuffer, 0, sampleCount - firstCount);
            }

            Volatile.Write(ref this.writeSamplePosition, write + sampleCount);
        }

        private void DeferAndDiscardCore()
        {
            this.renderDeferredAfterDiscard = true;
            Volatile.Write(ref this.readSamplePosition, Volatile.Read(ref this.writeSamplePosition));
            _ = Interlocked.Increment(ref this.discardVersion);
        }

        private void WakeRenderer()
        {
            try
            {
                _ = this.renderSignal?.Set();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private static void TryRaiseThreadPriority(Thread thread)
        {
            try
            {
                thread.Priority = ThreadPriority.AboveNormal;
            }
            catch (PlatformNotSupportedException)
            {
            }
            catch (ThreadStateException)
            {
            }
        }
    }

    public sealed class AudioOutputLimiter
    {
        private const float PeakTarget = 0.98f;
        private const float ReleaseSeconds = 0.15f;
        private readonly int sampleRate;
        private float gain = 1f;
        public AudioOutputLimiter(int sampleRate)
        {
            this.sampleRate = Math.Max(1, sampleRate);
        }

        public void ConvertToPcm16(ReadOnlySpan<float> input, Span<short> output, int frameCount)
        {
            int sampleCount = Math.Min(input.Length, output.Length);
            float blockGain = UpdateGain(input[..sampleCount], frameCount);
            for (int i = 0; i < sampleCount; i++)
            {
                float sample = float.IsFinite(input[i]) ? input[i] * blockGain : 0f;
                output[i] = (short)MathF.Round(Math.Clamp(sample, -PeakTarget, PeakTarget) * short.MaxValue);
            }
        }

        public void ProcessFloat32(Span<float> samples, int frameCount)
        {
            float blockGain = UpdateGain(samples, frameCount);
            for (int i = 0; i < samples.Length; i++)
            {
                float sample = float.IsFinite(samples[i]) ? samples[i] * blockGain : 0f;
                samples[i] = Math.Clamp(sample, -PeakTarget, PeakTarget);
            }
        }

        private float UpdateGain(ReadOnlySpan<float> input, int frameCount)
        {
            float peak = 0f;
            for (int i = 0; i < input.Length; i++)
            {
                float sample = input[i];
                if (float.IsFinite(sample))
                {
                    peak = Math.Max(peak, Math.Abs(sample));
                }
            }

            float desiredGain = peak > PeakTarget ? PeakTarget / peak : 1f;
            if (desiredGain < this.gain)
            {
                this.gain = desiredGain;
            }
            else
            {
                float release = 1f - MathF.Exp(-frameCount / (this.sampleRate * ReleaseSeconds));
                this.gain += (1f - this.gain) * release;
            }

            return this.gain;
        }
    }
}
