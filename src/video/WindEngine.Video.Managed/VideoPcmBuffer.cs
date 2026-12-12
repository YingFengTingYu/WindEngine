using WindEngine.Audio.Devices;
using ManagedCodecs;

namespace WindEngine.Video.Managed;

/// <summary>Only Advance writes decoded audio. The device consumes interleaved samples and owns the playback clock.</summary>
internal sealed class VideoPcmBuffer : IPcmSource, IDisposable
{
    private readonly Lock gate = new();
    private readonly int rate;
    private readonly int channels;
    private readonly int capacity;
    private readonly float[] samples;
    private long read, written;
    private volatile bool active;
    private readonly IAudioDevice device;
    private readonly IScheduledPcmOutput scheduled;
    private long origin, submitted;
    private volatile float volume = 1;
    internal float Volume
    {
        set
        {
            volume = value;
            if (scheduled != null) scheduled.Volume = value;
        }
    }

    internal VideoPcmBuffer(IAudioDevice device)
    {
        this.device = device;
        var format = device.MixFormat;
        rate = format.SampleRate;
        channels = format.ChannelCount;
        if (channels is not (1 or 2)) throw new NotSupportedException("Video output requires a mono or stereo mixer.");
        capacity = Math.Max(1, rate / 4);
        samples = new float[checked(capacity * channels)];
        scheduled = device.OpenScheduledOutput();
        if (scheduled == null)
        {
            try { device.RegisterSource(this, AudioBus.Direct); }
            catch (Exception error) { throw DisposalBatch.Preserve(error, Dispose); }
        }
    }

    public bool IsActive => active;

    // Only pause/seek/close synchronize with an in-flight output block. The
    // producer publishes whole converted packets without holding the callback lock.
    internal void UpdateOutput(TimeSpan elapsed)
    {
        active = true;
        if (scheduled == null) return;

        // A queue submission is not a consumption. Retain submitted samples until
        // the platform clock passes them, so pause can resubmit the unplayed tail.
        if (scheduled.PlayedFrames is not long played)
        {
            read += (long)Math.Round(elapsed.TotalSeconds * rate);
            origin = submitted = read;
            return;
        }
        read = Math.Max(read, origin + played);
        submitted = Math.Max(submitted, read);
        while (submitted < written)
        {
            int offset = (int)(submitted % capacity);
            int frames = (int)Math.Min(written - submitted, capacity - offset);
            scheduled.Submit(submitted - origin, samples.AsSpan(offset * channels, frames * channels));
            submitted += frames;
        }
    }

    internal void Pause()
    {
        if (!active) return;
        lock (gate) active = false;
        if (scheduled == null) return;
        if (scheduled.PlayedFrames is long played) read = Math.Max(read, origin + played);
        scheduled.Reset();
        origin = submitted = read;
    }

    public void Dispose()
    {
        lock (gate) active = false;
        if (scheduled != null) scheduled.Dispose();
        else device.UnregisterSource(this, AudioBus.Direct);
    }

    internal double Seconds => (double)Volatile.Read(ref read) / rate;
    internal bool HasRoom => written - Volatile.Read(ref read) < capacity;

    internal void Reset(double seconds)
    {
        Pause();
        origin = submitted = read = written = checked((long)Math.Round(seconds * rate));
    }

    // Returns false when this frame (including a preceding timestamp gap) needs more mixer space.
    internal bool Append(AudioFrame frame, double seconds, double endSeconds)
    {
        if (frame.Channels is not (1 or 2)) throw new NotSupportedException("Video audio must be mono or stereo.");
        long start = (long)Math.Round(seconds * rate);
        long end = (long)Math.Round(endSeconds * rate);
        long consumed = Volatile.Read(ref read);
        long limit = Math.Min(end, consumed + capacity);
        long cursor = Math.Max(consumed, written);
        for (; cursor < limit; cursor++)
        {
            float left = 0, right = 0;
            if (cursor >= start)
            {
                double index = Math.Clamp((cursor / (double)rate - seconds) * frame.SampleRate, 0, frame.SampleCount - 1);
                int first = (int)index, next = Math.Min(first + 1, frame.SampleCount - 1);
                float fraction = (float)(index - first);
                left = float.Lerp(frame.Samples[0][first], frame.Samples[0][next], fraction);
                right = frame.Channels == 1 ? left : float.Lerp(frame.Samples[1][first], frame.Samples[1][next], fraction);
            }
            int offset = (int)(cursor % capacity) * channels;
            samples[offset] = channels == 1 ? (left + right) * 0.5f : left;
            if (channels == 2) samples[offset + 1] = right;
        }
        Volatile.Write(ref written, cursor);
        return cursor >= end;
    }

    public void MixInto(float[] destination, int frameCount)
    {
        if (!active || !gate.TryEnter()) return;
        try
        {
            if (!active) return;
            long cursor = read;
            int available = (int)Math.Clamp(Volatile.Read(ref written) - cursor, 0, frameCount);
            float gain = volume;
            for (int i = 0; i < available; i++)
            {
                int offset = (int)((cursor + i) % capacity) * channels;
                for (int ch = 0; ch < channels; ch++)
                    destination[i * channels + ch] += gain * samples[offset + ch];
            }
            // A missed deadline is silence. Do not play late samples on the next callback.
            Volatile.Write(ref read, cursor + frameCount);
        }
        finally { gate.Exit(); }
    }
}
