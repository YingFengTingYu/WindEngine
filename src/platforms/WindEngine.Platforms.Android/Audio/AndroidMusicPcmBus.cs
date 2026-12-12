using WindEngine.Audio.Devices;
using WindEngine.Audio.Mixing;

namespace WindEngine.Platforms.Android.Audio;

/// <summary>AAudio consumes pre-rendered samples. Only OpenSL's managed feeder
/// may run a decoder on the output thread, outside its native callback.</summary>
internal sealed class AndroidMusicPcmBus : IMusicBus
{
    private readonly BufferedPcmBus queue;
    private readonly Lock handoff = new();
    private volatile bool feeder;
    private bool disposed;

    public AndroidMusicPcmBus(AudioFormat format, int blockFrames, int targetQueuedFrames, int maxQueuedFrames,
        bool useBackgroundThread, bool useOpenSlOutput)
    {
        feeder = useOpenSlOutput;
        queue = feeder
            ? new BufferedPcmBus(format, blockFrames, blockFrames, blockFrames * 2, false)
            : new BufferedPcmBus(format, blockFrames, targetQueuedFrames, maxQueuedFrames, useBackgroundThread);
    }

    public void RegisterSource(IPcmSource source) => queue.RegisterSource(source);
    public void UnregisterSource(IPcmSource source) => queue.UnregisterSource(source);
    public void WithLock(Action action) => queue.WithLock(action);
    public bool TryWithLock(Action action) => queue.TryWithLock(action);
    public void Discard() => queue.Discard();

    public void Pump()
    {
        lock (handoff)
        {
            if (disposed) return;
            if (feeder) queue.CommitPending();
            else queue.Pump();
        }
    }

    public void MixInto(float[] destination, int frameCount)
    {
        if (feeder)
        {
            try { queue.RenderBlock(); }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError($"Android music decoder failed: {ex.Message}");
            }
        }
        queue.MixInto(destination, frameCount);
    }

    /// <summary>Called only after the AAudio stream and its callbacks have stopped.</summary>
    public void UseOpenSlOutput()
    {
        lock (handoff)
        {
            if (disposed || feeder) return;
            queue.UseSynchronousProducer();
            feeder = true;
        }
    }

    public void Dispose()
    {
        lock (handoff)
        {
            if (disposed) return;
            disposed = true;
            queue.Dispose();
        }
    }
}
