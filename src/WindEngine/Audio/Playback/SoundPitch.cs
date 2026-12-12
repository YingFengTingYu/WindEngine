using System;

namespace WindEngine.Audio.Playback
{
    public static class SoundPitch
    {
        // Match the frequency limits applied by the original DirectSound backend.
        private const double MinimumFrequency = 100.0;
        private const double MaximumFrequency = 100000.0;
        private const double SemitoneRatio = 1.0594630943592953;
        public static float GetPlaybackRate(double semitoneSteps, int sourceSampleRate)
        {
            if (sourceSampleRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sourceSampleRate));
            }

            if (!double.IsFinite(semitoneSteps)) throw new ArgumentOutOfRangeException(nameof(semitoneSteps));
            double frequency = Math.Pow(SemitoneRatio, semitoneSteps) * sourceSampleRate;
            double clampedFrequency = Math.Clamp(frequency, MinimumFrequency, MaximumFrequency);
            return (float)(clampedFrequency / sourceSampleRate);
        }
    }
}
