using System.Text.Json;

namespace WindEngine.Animation
{
    public enum CurveMode { Linear, Step, Hermite, Bezier }
    public enum CurveWrap { Clamp, Repeat, PingPong }

    /// <summary>Mode belongs to the outgoing segment. Handles are slopes for Hermite and absolute control values for Bezier.</summary>
    public readonly record struct CurveKey(float Time, float Value, CurveMode Mode = CurveMode.Linear,
        float In = 0, float Out = 0);

    /// <summary>Immutable scalar track in caller-defined time units. Exact keys always return their own value.</summary>
    public sealed class Curve
    {
        private readonly CurveKey[] keys;
        public IReadOnlyList<CurveKey> Keys { get; }
        public float Start => keys[0].Time;
        public float End => keys[^1].Time;

        public Curve(params CurveKey[] keys)
        {
            BclCompat.ThrowIfNull(keys);
            if (keys.Length == 0) throw new ArgumentException("A curve needs a key.", nameof(keys));
            this.keys = (CurveKey[])keys.Clone();
            for (int i = 0; i < keys.Length; i++)
            {
                CurveKey key = this.keys[i];
                if (!float.IsFinite(key.Time) || !float.IsFinite(key.Value) || !float.IsFinite(key.In) ||
                    !float.IsFinite(key.Out) || (uint)key.Mode > (uint)CurveMode.Bezier ||
                    (i > 0 && key.Time <= this.keys[i - 1].Time))
                {
                    throw new ArgumentException("Keys must be finite with strictly increasing times and valid modes.", nameof(keys));
                }
            }
            Keys = Array.AsReadOnly(this.keys);
        }

        private readonly struct Segment
        {
            private readonly double a, b, c, d;
            internal Segment(CurveKey left, CurveKey right)
            {
                d = left.Value;
                double delta = right.Value - d;
                double duration = (double)right.Time - left.Time;
                if (left.Mode is CurveMode.Step or CurveMode.Linear)
                {
                    a = b = 0;
                    c = left.Mode == CurveMode.Step ? 0 : delta;
                    return;
                }
                c = left.Mode == CurveMode.Hermite ? duration * left.Out : 3 * (left.Out - d);
                double endSlope = left.Mode == CurveMode.Hermite ? duration * right.In : 3 * ((double)right.Value - right.In);
                a = c + endSlope - 2 * delta;
                b = delta - a - c;
            }

            internal double Value(double u) => ((a * u + b) * u + c) * u + d;
            internal double Slope(double u) => (3 * a * u + 2 * b) * u + c;

            // Split cubics at their stationary points before searching each monotone interval.
            internal int Cuts(Span<double> cuts)
            {
                int n = 0;
                double disc = b * b - 3 * a * c;
                if (a != 0 && disc > 0)
                {
                    double r = Math.Sqrt(disc);
                    double u = (-b - r) / (3 * a), v = (-b + r) / (3 * a);
                    if (u > v) (u, v) = (v, u);
                    if (u > 0 && u < 1) cuts[n++] = u;
                    if (v > 0 && v < 1) cuts[n++] = v;
                }
                else if (a == 0 && b != 0)
                {
                    double u = -c / (2 * b);
                    if (u > 0 && u < 1) cuts[n++] = u;
                }
                cuts[n++] = 1;
                return n;
            }
        }

        public float Evaluate(float time, CurveWrap wrap = CurveWrap.Clamp) => Sample(time, wrap, false);
        public float Derivative(float time, CurveWrap wrap = CurveWrap.Clamp) => Sample(time, wrap, true);

        private float Sample(double time, CurveWrap wrap, bool derivative)
        {
            if (!double.IsFinite(time)) throw new ArgumentOutOfRangeException(nameof(time));
            if ((uint)wrap > (uint)CurveWrap.PingPong) throw new ArgumentOutOfRangeException(nameof(wrap));
            if (keys.Length == 1) return derivative ? 0 : keys[0].Value;
            double direction = 1;
            if (time < Start || time > End)
            {
                if (wrap == CurveWrap.Clamp) return derivative ? 0 : time < Start ? keys[0].Value : keys[^1].Value;
                double length = (double)End - Start;
                double period = wrap == CurveWrap.Repeat ? length : length * 2;
                double offset = (time - Start) % period;
                if (offset < 0) offset += period;
                if (offset > length)
                {
                    direction = -1;
                    offset = period - offset;
                }
                time = Start + offset;
            }

            int lo = 0, hi = keys.Length - 1;
            while (hi - lo > 1)
            {
                int mid = lo + (hi - lo) / 2;
                if (keys[mid].Time <= time) lo = mid;
                else hi = mid;
            }
            CurveKey left = keys[lo], right = keys[hi];
            if (!derivative && time == right.Time) return right.Value;
            double duration = (double)right.Time - left.Time;
            double u = (time - left.Time) / duration;
            Segment segment = new(left, right);
            return (float)(derivative ? direction * segment.Slope(u) / duration : segment.Value(u));
        }

        /// <summary>First closest time in the authored interval, including extrema and discontinuous steps.</summary>
        public float FindClosestTime(float value)
        {
            if (!float.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value));
            double error = Math.Abs((double)value - keys[0].Value);
            float best = Start;
            Span<double> cuts = stackalloc double[3];
            for (int i = 1; i < keys.Length && error > 0; i++)
            {
                CurveKey left = keys[i - 1], right = keys[i];
                Segment segment = new(left, right);
                int count = segment.Cuts(cuts);
                for (int j = 0; j < count && left.Mode != CurveMode.Step; j++)
                {
                    double low = j == 0 ? 0 : cuts[j - 1], high = cuts[j];
                    double from = segment.Value(low), to = segment.Value(high);
                    if (value > Math.Min(from, to) && value < Math.Max(from, to))
                    {
                        for (int k = 0; k < 40; k++)
                        {
                            double mid = (low + high) * .5;
                            if ((segment.Value(mid) < value) == (from < to)) low = mid;
                            else high = mid;
                        }
                        return (float)(left.Time + ((double)right.Time - left.Time) * high);
                    }
                    if (Math.Abs(to - value) < error)
                    {
                        error = Math.Abs(to - value);
                        best = (float)(left.Time + ((double)right.Time - left.Time) * high);
                    }
                }
                if (Math.Abs((double)right.Value - value) < error)
                {
                    best = right.Time;
                    error = Math.Abs((double)right.Value - value);
                }
            }
            return best;
        }

        public static Curve FromJson(string json)
        {
            using JsonDocument document = JsonDocument.Parse(json);
            List<CurveKey> keys = new();
            foreach (JsonElement key in document.RootElement.EnumerateArray())
            {
                CurveMode mode = CurveMode.Linear;
                if (key.TryGetProperty("mode", out JsonElement kind))
                {
                    // The phone runtime has the non-generic Enum.Parse overload only.
                    try { mode = (CurveMode)Enum.Parse(typeof(CurveMode), kind.GetString()!, true); }
                    catch (Exception error) when (error is ArgumentException or OverflowException)
                    {
                        throw new JsonException("Unknown curve mode.");
                    }
                }
                keys.Add(new(key.GetProperty("time").GetSingle(), key.GetProperty("value").GetSingle(), mode,
                    key.TryGetProperty("in", out JsonElement input) ? input.GetSingle() : 0,
                    key.TryGetProperty("out", out JsonElement output) ? output.GetSingle() : 0));
            }
            return new Curve(keys.ToArray());
        }
    }
}
