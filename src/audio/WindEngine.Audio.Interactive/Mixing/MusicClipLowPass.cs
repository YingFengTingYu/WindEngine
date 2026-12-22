namespace WindEngine.Audio.Interactive;

internal sealed class MusicClipLowPass
{
    private ChannelHistory left;
    private ChannelHistory right;
    private long nextFrame = long.MinValue;
    private double previousPercent;
    private bool enabled;
    private double inputGain;
    private double feedback1;
    private double feedback2;

    internal void Process(ref float leftSample, ref float rightSample, long frame, int sampleRate, double percent)
    {
        if (frame != nextFrame)
        {
            left = default;
            right = default;
        }
        nextFrame = frame + 1;

        if (percent != previousPercent)
        {
            previousPercent = percent;
            double cutoff = CutoffHz(percent);
            enabled = percent > 0 && cutoff < sampleRate * .5;
            if (enabled)
            {
                // Bilinear-transform Butterworth low-pass with unity DC gain.
                double g = Math.Tan(Math.PI * cutoff / sampleRate);
                double gSquared = g * g;
                double rootTwoG = Math.Sqrt(2) * g;
                double denominator = 1 + rootTwoG + gSquared;
                inputGain = gSquared / denominator;
                feedback1 = 2 * (gSquared - 1) / denominator;
                feedback2 = (1 - rootTwoG + gSquared) / denominator;
            }
        }

        leftSample = ProcessChannel(ref left, leftSample);
        rightSample = ProcessChannel(ref right, rightSample);
    }

    private float ProcessChannel(ref ChannelHistory channel, float sample)
    {
        double output = enabled
            ? inputGain * (sample + 2 * channel.Input1 + channel.Input2)
                - feedback1 * channel.Output1 - feedback2 * channel.Output2
            : sample;
        channel.Input2 = channel.Input1;
        channel.Input1 = sample;
        channel.Output2 = channel.Output1;
        channel.Output1 = output;
        return (float)output;
    }

    private static double CutoffHz(double percent)
    {
        // Approximate the published Wwise 2015 LPF table, including its knee at 30%.
        return percent <= 30 ? 20000 - 13000 * percent / 30 : 7000 * Math.Exp(-.08616 * (percent - 30));
    }

    private struct ChannelHistory
    {
        internal double Input1, Input2;
        internal double Output1, Output2;
    }
}
