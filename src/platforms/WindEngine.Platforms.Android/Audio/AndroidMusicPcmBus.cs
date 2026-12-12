using WindEngine.Audio.Devices;
using WindEngine.Audio.Mixing;
using System;
using System.Collections.Generic;
using System.Threading;

namespace WindEngine.Platforms.Android.Audio
{
    /// <summary>
    /// Selects Android's music producer without changing the shared PCM queue:
    /// AAudio uses background rendering; OpenSL's feeder renders one block at a time.
    /// </summary>
    internal sealed class AndroidMusicPcmBus : IMusicBus
    {
        private readonly object controlSync = new();
        private readonly List<IPcmSource> sources = [];
        private readonly AudioFormat format;
        private readonly int blockFrames;
        private BufferedPcmBus bufferedBus;
        private volatile bool renderOnOutputThread;
        private bool renderDeferredAfterDiscard;
        private bool disposed;
        public AndroidMusicPcmBus(AudioFormat format, int blockFrames, int targetQueuedFrames, int maxQueuedFrames, bool useBackgroundThread, bool useOpenSlOutput)
        {
            this.format = format;
            this.blockFrames = blockFrames;
            renderOnOutputThread = useOpenSlOutput;
            bufferedBus = useOpenSlOutput ? CreateOutputDrivenBus() : new BufferedPcmBus(format, blockFrames, targetQueuedFrames, maxQueuedFrames, useBackgroundThread);
        }

        public void RegisterSource(IPcmSource source)
        {
            lock (controlSync)
            {
                bufferedBus.RegisterSource(source);
                sources.Add(source);
            }
        }

        public void UnregisterSource(IPcmSource source)
        {
            lock (controlSync)
            {
                if (sources.Remove(source))
                {
                    bufferedBus.UnregisterSource(source);
                    renderDeferredAfterDiscard = true;
                }
            }
        }

        public void WithLock(Action action)
        {
            lock (controlSync)
            {
                bufferedBus.WithLock(action);
            }
        }

        public bool TryWithLock(Action action)
        {
            if (!Monitor.TryEnter(controlSync))
            {
                return false;
            }

            try
            {
                return bufferedBus.TryWithLock(action);
            }
            finally
            {
                Monitor.Exit(controlSync);
            }
        }

        public void Discard()
        {
            lock (controlSync)
            {
                bufferedBus.Discard();
                renderDeferredAfterDiscard = true;
            }
        }

        public void Pump()
        {
            lock (controlSync)
            {
                if (disposed)
                {
                    return;
                }

                renderDeferredAfterDiscard = false;
                if (!renderOnOutputThread)
                {
                    bufferedBus.Pump();
                }
            }
        }

        public void MixInto(float[] destination, int frameCount)
        {
            if (!renderOnOutputThread)
            {
                // AAudio's realtime callback keeps consuming the original queue.
                bufferedBus.MixInto(destination, frameCount);
                return;
            }

            // Only OpenSL's managed feeder reaches this path, not the native callback.
            // Finish pending controls before rendering: skipping a busy lock would
            // enqueue a full block of effects without music, even for brief contention.
            try
            {
                lock (controlSync)
                {
                    if (disposed || renderDeferredAfterDiscard)
                    {
                        return;
                    }

                    bufferedBus.Pump();
                    bufferedBus.MixInto(destination, frameCount);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError($"Android music decoder failed: {ex.Message}");
            }
        }

        /// <summary>Called only after the AAudio stream and its callbacks have stopped.</summary>
        public void UseOpenSlOutput()
        {
            lock (controlSync)
            {
                if (disposed || renderOnOutputThread)
                {
                    return;
                }

                // Defer before disposal so even a late background worker cannot
                // decode these sources after the new feeder takes ownership.
                bufferedBus.Discard();
                bufferedBus.Dispose();
                bufferedBus = CreateOutputDrivenBus();
                foreach (IPcmSource source in sources)
                {
                    bufferedBus.RegisterSource(source);
                }

                renderOnOutputThread = true;
            }
        }

        public void Dispose()
        {
            lock (controlSync)
            {
                if (disposed)
                {
                    return;
                }

                disposed = true;
                bufferedBus.Discard();
                bufferedBus.Dispose();
                sources.Clear();
            }
        }

        private BufferedPcmBus CreateOutputDrivenBus()
        {
            return new BufferedPcmBus(format, blockFrames, blockFrames, blockFrames * 2, false);
        }
    }
}
