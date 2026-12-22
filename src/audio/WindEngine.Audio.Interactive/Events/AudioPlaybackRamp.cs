namespace WindEngine.Audio.Interactive;

internal readonly record struct AudioPlaybackRamp(double From, double To, long Start, long Duration, int Curve)
{
    public double At(long time) => AudioInterpolation.Between(From, To, (double)(time - Start) / Duration, Curve);
    public bool IsComplete(long time) => time - Start >= Duration;
}
