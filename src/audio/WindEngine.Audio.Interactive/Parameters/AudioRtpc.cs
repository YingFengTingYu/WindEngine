namespace WindEngine.Audio.Interactive;

internal sealed record AudioRtpcPoint(double At, double Value, int Curve);

internal sealed record AudioRtpcCurve(uint Parameter, int PropertyId, int Scaling, AudioRtpcPoint[] Points)
{
    internal const int Volume = 0;
    internal const int Pitch = 2;
    internal const int LowPass = 3;
    internal const int HighPass = 4;
    internal const int Pan = 5;

    internal bool IsValid()
    {
        if (Parameter == 0 || PropertyId is not (Volume or Pitch or LowPass or HighPass or Pan) ||
            Scaling != 0 && !(PropertyId == Volume && Scaling == 2) || Points.Length == 0)
            return false;

        double previous = double.NegativeInfinity;
        foreach (var point in Points)
        {
            if (!double.IsFinite(point.At) || point.At <= previous || !double.IsFinite(point.Value) || point.Curve is < 0 or > 9)
                return false;
            previous = point.At;
        }
        return true;
    }

    internal double Evaluate(double input)
    {
        double value = Points[0].Value;
        if (input > Points[0].At)
        {
            for (int i = 1; i < Points.Length; i++)
            {
                var end = Points[i];
                if (input < end.At)
                {
                    var start = Points[i - 1];
                    double fraction = (input - start.At) / (end.At - start.At);
                    value = AudioInterpolation.Between(start.Value, end.Value, fraction, start.Curve);
                    break;
                }
                value = end.Value;
            }
        }

        if (Scaling == 0) return value;
        // Wwise v88 normalized linear gain converted to decibels after interpolation.
        return value <= -1 ? -96.3 : 20 * Math.Log10(1 + Math.Min(value, 1));
    }
}

internal static class AudioInterpolation
{
    internal static double Between(double start, double end, double fraction, int curve)
    {
        if (fraction <= 0) return start;
        if (fraction >= 1) return end;
        double weight = curve switch
        {
            0 => 1 - Math.Pow(1 - fraction, 3),
            1 => Math.Sin(fraction * Math.PI / 2),
            2 => fraction * (3 - fraction) / 2,
            3 => fraction < 0.5 ? Math.Sin(Math.PI * fraction) / 2 : 1 - Math.Sin(Math.PI * (1 - fraction)) / 2,
            4 => fraction,
            5 => (1 - Math.Cos(fraction * Math.PI)) / 2,
            6 => fraction * (fraction + 1) / 2,
            7 => 1 - Math.Cos(fraction * Math.PI / 2),
            8 => fraction * fraction * fraction,
            9 => 0,
            _ => throw new ArgumentOutOfRangeException(nameof(curve))
        };
        return start * (1 - weight) + end * weight;
    }
}
