using WindEngine.Audio.Devices;
using ManagedCodecs;

namespace WindEngine;

/// <summary>Only Advance writes decoded audio. The device consumes interleaved samples and owns the playback clock.</summary>
internal sealed class VideoPcmBuffer : IPcmSource
{
    private readonly Lock gate = new();
    private readonly int rate;
    private readonly int channels;
    private readonly int capacity;
    private readonly float[] samples;
    private long read, written;
    private volatile bool active;
    internal volatile float Volume = 1;

    internal VideoPcmBuffer(AudioFormat format)
    {
        rate = format.SampleRate;
        channels = format.ChannelCount;
        if (channels is not (1 or 2)) throw new NotSupportedException("Video output requires a mono or stereo mixer.");
        capacity = Math.Max(1, rate / 4);
        samples = new float[checked(capacity * channels)];
    }

    public bool IsActive => active;
    internal void SetActive(bool value) { lock (gate) active = value; }
    internal double Seconds { get { lock (gate) return (double)read / rate; } }
    internal bool HasRoom { get { lock (gate) return written - read < capacity; } }

    internal void Reset(double seconds)
    {
        lock (gate)
        {
            active = false;
            read = written = checked((long)Math.Round(seconds * rate));
        }
    }

    // Returns false when this frame (including a preceding timestamp gap) needs more mixer space.
    internal bool Append(AudioFrame frame, double seconds)
    {
        if (frame.SampleCount == 0) return true;
        if (frame.Channels is not (1 or 2)) throw new NotSupportedException("Video audio must be mono or stereo.");
        long start = (long)Math.Round(seconds * rate);
        long end = (long)Math.Round((seconds + (double)frame.SampleCount / frame.SampleRate) * rate);
        lock (gate)
        {
            long limit = Math.Min(end, read + capacity);
            for (; written < limit; written++)
            {
                float left = 0, right = 0;
                if (written >= start)
                {
                    double index = Math.Clamp((written / (double)rate - seconds) * frame.SampleRate, 0, frame.SampleCount - 1);
                    int first = (int)index, next = Math.Min(first + 1, frame.SampleCount - 1);
                    float fraction = (float)(index - first);
                    left = float.Lerp(frame.Samples[0][first], frame.Samples[0][next], fraction);
                    right = frame.Channels == 1 ? left : float.Lerp(frame.Samples[1][first], frame.Samples[1][next], fraction);
                }
                int offset = (int)(written % capacity) * channels;
                samples[offset] = channels == 1 ? (left + right) * 0.5f : left;
                if (channels == 2) samples[offset + 1] = right;
            }
            return written >= end;
        }
    }

    public void MixInto(float[] destination, int frameCount)
    {
        lock (gate)
        {
            if (!active) return;
            int available = (int)Math.Min(frameCount, written - read);
            float gain = Volume;
            for (int i = 0; i < available; i++)
            {
                int offset = (int)((read + i) % capacity) * channels;
                for (int ch = 0; ch < channels; ch++)
                    destination[i * channels + ch] += gain * samples[offset + ch];
            }
            // Device time advances across underruns. Append skips samples that are already late.
            read += frameCount;
            written = Math.Max(written, read);
        }
    }
}
