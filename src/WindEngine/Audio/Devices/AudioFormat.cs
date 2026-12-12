namespace WindEngine.Audio.Devices;

public readonly struct AudioFormat
{
    public AudioFormat(int sampleRate, int channelCount)
    {
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        if (channelCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(channelCount));
        }

        SampleRate = sampleRate;
        ChannelCount = channelCount;
    }

    public int SampleRate { get; }
    public int ChannelCount { get; }

    public int GetSampleCount(int frameCount)
    {
        return checked(frameCount * ChannelCount);
    }
}
