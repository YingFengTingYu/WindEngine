namespace WindEngine.Audio.Mixing
{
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
                float sample = float.IsFinite(BclCompat.ReadAt(input,i)) ? BclCompat.ReadAt(input,i) * blockGain : 0f;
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
                float sample = BclCompat.ReadAt(input,i);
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
