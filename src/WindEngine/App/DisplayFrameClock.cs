namespace WindEngine.App;

/// <summary>Samples presentation timestamps without feeding callback arrival jitter into simulation.</summary>
internal sealed class DisplayFrameClock
{
    private double previous;
    internal void Reset() => previous = 0;

    internal double Sample(double timestamp, double target, int preferredRate)
    {
        double current = double.IsFinite(target) && target > 0 ? target : timestamp;
        double elapsed = previous > 0 && current > previous ? current - previous : target - timestamp;
        previous = current;
        return double.IsFinite(elapsed) && elapsed > 0 ? elapsed : 1d / preferredRate;
    }
}
