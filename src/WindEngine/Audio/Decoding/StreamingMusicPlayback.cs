namespace WindEngine.Audio.Decoding;

/// <summary>Block decoding, stereo interpolation and transport shared by compressed streams.
/// Position tracks consumed frames, independent of reader lookahead and output block size.</summary>
internal abstract class StreamingMusicPlayback(Func<double> volume, int outputRate) : MusicPlayback(volume, outputRate)
{
    private float[] samples;
    private int channels;
    private int sampleRate;
    private long totalFrames;
    private int offset;
    private int count;
    private long position;
    private long phase;
    private (float Left, float Right) current;
    private (float Left, float Right) next;
    private bool hasCurrent;
    private bool hasNext;
    private bool disposed;

    protected abstract int ReadSamples(float[] destination, int count);
    protected abstract long SeekReader(long frame);
    protected abstract void CloseReader();

    protected void Initialize(int channelCount, int rate, long frames)
    {
        if (channelCount < 1 || rate <= 0 || frames <= 0)
            throw new InvalidDataException("Invalid or empty music stream.");
        channels = channelCount;
        sampleRate = rate;
        totalFrames = frames;
        samples = new float[checked(4096 * channels)];
        Prime();
        if (!hasCurrent) throw new InvalidDataException("Music stream has no decodable frames.");
    }

    public override double GetDurationSeconds() => totalFrames / (double)sampleRate;
    public override double GetPositionSeconds() => Math.Min(position + phase / (double)OutputSampleRate, totalFrames) / sampleRate;

    public override bool SetPositionSeconds(double seconds)
    {
        if (disposed || !double.IsFinite(seconds)) return false;
        return Seek(seconds >= GetDurationSeconds() ? totalFrames : (long)(Math.Max(0, seconds) * sampleRate));
    }

    // Interactive clips are addressed in mix frames. Keep the fractional source
    // position on a jump, including a jump into a resampled loop.
    internal bool SeekOutputFrame(long frame)
    {
        long source = checked(frame / OutputSampleRate * sampleRate);
        long remainder = frame % OutputSampleRate * sampleRate;
        source += remainder / OutputSampleRate;
        if (source >= totalFrames || !Seek(source)) return false;
        phase = remainder % OutputSampleRate;
        return true;
    }

    protected override void SeekForPlay(int order)
    {
        BclCompat.ThrowIfDisposed(disposed, this);
        if ((position != 0 || phase != 0 || !hasCurrent) && !Seek(0))
            throw new InvalidDataException("Could not restart music.");
    }

    public override void MixInto(float[] destination, int frameCount) => ReadFrames(destination, frameCount);

    internal int ReadFrames(float[] destination, int frameCount)
    {
        if (!IsActive || disposed) return 0;
        if ((uint)frameCount > (uint)(destination.Length / StereoChannels))
            throw new ArgumentOutOfRangeException(nameof(frameCount));

        float gain = CurrentGain();
        for (int frame = 0; frame < frameCount; frame++)
        {
            if (!hasCurrent && (!Loop || !Seek(0)))
            {
                Stop();
                return frame;
            }

            if (gain > 0)
            {
                var following = hasNext ? next : current;
                float weight = phase / (float)OutputSampleRate;
                int index = frame * StereoChannels;
                destination[index] += (current.Left + (following.Left - current.Left) * weight) * gain;
                destination[index + 1] += (current.Right + (following.Right - current.Right) * weight) * gain;
            }

            // Integer phase keeps the final sample and loop boundary exact across calls.
            phase += sampleRate;
            while (phase >= OutputSampleRate)
            {
                phase -= OutputSampleRate;
                position++;
                hasCurrent = hasNext;
                current = next;
                hasNext = hasCurrent && ReadFrame(out next);
                if (hasCurrent) continue;
                long remaining = phase;
                if (!Loop || !Seek(0))
                {
                    Stop();
                    return frame + 1;
                }
                phase = remaining;
            }
        }
        return frameCount;
    }

    private bool Seek(long frame)
    {
        position = frame;
        phase = 0;
        hasCurrent = hasNext = false;
        if (frame == totalFrames) return true;

        // MPEG frames and trimmed Ogg pages can land before the desired sample.
        long remaining = frame - SeekReader(frame);
        while (remaining > 0)
        {
            int read = ReadSamples(samples, (int)Math.Min(remaining, samples.Length / channels) * channels);
            if (read < channels) return false;
            remaining -= read / channels;
        }
        Prime();
        return hasCurrent;
    }

    private void Prime()
    {
        offset = count = 0;
        hasCurrent = ReadFrame(out current);
        hasNext = hasCurrent && ReadFrame(out next);
    }

    private bool ReadFrame(out (float Left, float Right) frame)
    {
        if (offset + channels > count)
        {
            offset = 0;
            count = ReadSamples(samples, samples.Length);
            if (count < channels)
            {
                frame = default;
                return false;
            }
        }

        float left = samples[offset];
        frame = (left, channels > 1 ? samples[offset + 1] : left);
        offset += channels;
        return true;
    }

    public override void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Stop();
        CloseReader();
    }
}
