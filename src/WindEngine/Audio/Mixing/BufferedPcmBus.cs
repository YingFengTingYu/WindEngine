#nullable enable annotations
using WindEngine.Audio.Devices;

namespace WindEngine.Audio.Mixing
{
    /// <summary>
    /// Renders streaming sources ahead into a fixed SPSC Float32 ring buffer.
    /// </summary>
    public sealed class BufferedPcmBus : IMusicBus
    {
        private readonly AudioFormat format;
        private readonly int blockFrames;
        private int targetQueuedFrames;
        private readonly object sourceSync = new();
        private readonly List<IPcmSource> sources = [];
        private readonly float[] renderBuffer;
        private readonly float[] ringBuffer;
        private readonly AutoResetEvent renderSignal;
        private readonly Thread renderThread;
        private long readSamplePosition;
        private long writeSamplePosition;
        private readonly float[] consumerBuffer;
        private volatile bool renderDeferredAfterDiscard;
        private volatile bool synchronous;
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

            if ((long)maxQueuedFrames < (long)targetQueuedFrames + blockFrames)
            {
                throw new ArgumentOutOfRangeException(nameof(maxQueuedFrames));
            }

            if (format.ChannelCount != 2) throw new ArgumentException("Expected stereo PCM.", nameof(format));
            this.format = format;
            this.blockFrames = blockFrames;
            this.targetQueuedFrames = targetQueuedFrames;
            this.renderBuffer = new float[format.GetSampleCount(blockFrames)];
            this.ringBuffer = new float[format.GetSampleCount(maxQueuedFrames)];
            this.consumerBuffer = new float[format.GetSampleCount(targetQueuedFrames)];
            synchronous = !useBackgroundThread;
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
            BclCompat.ThrowIfNull(source);
            lock (this.sourceSync)
            {
                BclCompat.ThrowIfDisposed(disposed, this);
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

        /// <summary>Hand off production after the output has stopped. Keep already
        /// decoded samples and drain them before rendering a block at a time.</summary>
        internal void UseSynchronousProducer()
        {
            lock (sourceSync)
            {
                BclCompat.ThrowIfDisposed(disposed, this);
                targetQueuedFrames = blockFrames;
                if (synchronous) return;
                WakeRenderer();
                synchronous = true;
            }
        }

        // A managed feeder can commit controls on one thread and produce the
        // next block on another. It must not undo a concurrent discard.
        internal void CommitPending()
        {
            lock (sourceSync) renderDeferredAfterDiscard = false;
        }

        internal void RenderBlock() => FillToTarget(blockFrames);

        public void Pump()
        {
            if (synchronous || this.renderDeferredAfterDiscard)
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
                    catch (Exception ex) when (!synchronous)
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
            if ((uint)frameCount > (uint)(destination.Length / format.ChannelCount))
                throw new ArgumentOutOfRangeException(nameof(frameCount));
            if (disposed || frameCount == 0) return;

            int requestedSamples = format.GetSampleCount(frameCount);
            long read = Volatile.Read(ref readSamplePosition);
            long write = Volatile.Read(ref writeSamplePosition);
            int available = (int)Math.Min(write - read, requestedSamples);
            // Discard can advance read and let the producer overwrite this entire
            // region. Commit the snapshot before adding to the caller's existing mix.
            // Subtracting overwritten samples on a lost race would corrupt other buses.
            if (available > 0 && available <= consumerBuffer.Length)
            {
                int start = (int)(read % ringBuffer.Length);
                int first = Math.Min(available, ringBuffer.Length - start);
                ringBuffer.AsSpan(start, first).CopyTo(consumerBuffer);
                ringBuffer.AsSpan(0, available - first).CopyTo(consumerBuffer.AsSpan(first));
                if (Interlocked.CompareExchange(ref readSamplePosition, read + available, read) == read)
                {
                    for (int i = 0; i < available; i++) destination[i] += consumerBuffer[i];
                }
            }

            if (!synchronous && !renderDeferredAfterDiscard && QueuedFrames < targetQueuedFrames) WakeRenderer();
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
            using var signal = renderSignal;
            while (!this.disposed && !synchronous)
            {
                try
                {
                    FillToTarget(background: true);
                }
                catch (Exception ex)
                {
                    Debug.Log(DebugType.Error, $"Music decoder failed: {ex.Message}");
                }

                if (!this.disposed && !synchronous)
                {
                    _ = signal.WaitOne(10);
                }
            }
        }

        private void FillToTarget(int maxFrames = int.MaxValue, bool background = false)
        {
            while (!this.disposed && maxFrames > 0 && !this.renderDeferredAfterDiscard && QueuedFrames < this.targetQueuedFrames)
            {
                lock (this.sourceSync)
                {
                    if (this.disposed || this.renderDeferredAfterDiscard || (background && synchronous))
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
                    BclCompat.Clear(this.renderBuffer, 0, sampleCount);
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
        }

        private void WakeRenderer()
        {
            try
            {
                if (!synchronous) _ = this.renderSignal?.Set();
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
}
