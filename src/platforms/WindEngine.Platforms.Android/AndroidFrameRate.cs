namespace WindEngine.Platforms.Android;

// Android can supply a divisor of the display mode. An unsupported vote (e.g. 90
// on a 120 Hz panel) may instead keep callbacks at 60. Request the lowest usable
// cadence and leave the original render cap to PresentationController.
internal static class AndroidFrameRate
{
    internal static float Vote(float target, ReadOnlySpan<float> modes)
    {
        if (target <= 0) return 0;
        float best = float.PositiveInfinity, highest = 0;
        foreach (float hz in modes)
        {
            if (hz is not (>= 1 and <= 1000)) continue;
            highest = Math.Max(highest, hz);
            // Include 59.94 / 119.88 Hz in their nominal integer families.
            int divisor = (int)(hz / (float)(target * .999));
            if (divisor > 0) best = Math.Min(best, hz / divisor);
        }
        if (float.IsFinite(best)) return best;
        return highest > 0 ? highest : target;
    }
}
