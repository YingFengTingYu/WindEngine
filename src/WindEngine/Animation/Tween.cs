using System.Numerics;
using WindEngine.Graphics.Drawing;

namespace WindEngine.Animation;

/// <summary>Curves take normalized time. Overshoot is preserved until the result is converted to a color.</summary>
public static class Ease
{
    public static float Linear(float t) => t;
    public static float InQuad(float t) => t * t;
    public static float OutQuad(float t) => t * (2 - t);
    public static float InOutQuad(float t) => t < .5f ? 2 * t * t : 1 - 2 * (1 - t) * (1 - t);
    public static float InCubic(float t) => t * t * t;
    public static float OutCubic(float t) => 1 - InCubic(1 - t);
    public static float InOutCubic(float t) => t < .5f ? 4 * InCubic(t) : 1 - 4 * InCubic(1 - t);
    public static float InOutSine(float t) => .5f - .5f * MathF.Cos(MathF.PI * t);
    public static float SmoothStep(float t) => t * t * (3 - 2 * t);
    public static float InBack(float t) => t * t * (2.70158f * t - 1.70158f);
    public static float OutBack(float t) => 1 - InBack(1 - t);
    public static float OutBounce(float t)
    {
        if (t < 1 / 2.75f) return 7.5625f * t * t;
        if (t < 2 / 2.75f) { t -= 1.5f / 2.75f; return 7.5625f * t * t + .75f; }
        if (t < 2.5f / 2.75f) { t -= 2.25f / 2.75f; return 7.5625f * t * t + .9375f; }
        t -= 2.625f / 2.75f;
        return 7.5625f * t * t + .984375f;
    }

    /// <summary>Invert the x component before evaluating y, as for a CSS timing function.</summary>
    public static Func<float, float> CubicBezier(float x1, float y1, float x2, float y2)
    {
        if (!(x1 >= 0 && x1 <= 1 && x2 >= 0 && x2 <= 1) || !float.IsFinite(y1) || !float.IsFinite(y2))
            throw new ArgumentOutOfRangeException(nameof(x1), "Expected finite controls with x in [0, 1].");
        static double Point(double u, double a, double b) =>
            u * (3 * (1 - u) * ((1 - u) * a + u * b) + u * u);
        return t =>
        {
            if (t <= 0 || t >= 1) return Math.Clamp(t, 0, 1);
            double low = 0, high = 1;
            for (int i = 0; i < 26; i++)
            {
                double u = (low + high) * .5;
                if (Point(u, x1, x2) < t) low = u;
                else high = u;
            }
            return (float)Point((low + high) * .5, y1, y2);
        };
    }

    /// <summary>Sample an interval in ticks, seconds or any consistent time unit.</summary>
    public static float Evaluate(double start, double end, double now, float from, float to, Func<float, float>? curve = null)
    {
        if (!double.IsFinite(start) || !double.IsFinite(end) || !double.IsFinite(now) || end < start)
            throw new ArgumentOutOfRangeException(nameof(end));
        if (now < start) return from;
        if (now >= end) return to;
        float t = (float)((now - start) / (end - start));
        return from + (to - from) * (curve?.Invoke(t) ?? t);
    }
}

/// <summary>A reusable property track. Its setter must be safe to sample more than once.</summary>
public sealed class Tween
{
    private readonly Action<float> apply;
    private readonly Func<float, float>? ease;
    public double Duration { get; }

    private Tween(double duration, Action<float> apply, Func<float, float>? ease)
    {
        CheckTime(duration);
        Duration = duration;
        this.apply = apply;
        this.ease = ease;
    }

    internal static void CheckTime(double value)
    {
        if (!double.IsFinite(value) || value < 0) throw new ArgumentOutOfRangeException(nameof(value));
    }

    public void Sample(double seconds)
    {
        CheckTime(seconds);
        float t = Duration == 0 ? 1 : (float)Math.Min(1, seconds / Duration);
        apply(t is 0 or 1 ? t : ease?.Invoke(t) ?? t);
    }

    // A zero-duration track is already at its final value when sampled at exactly zero.
    internal void Rewind() => apply(0);

    public static TweenSequence Sequence() => new();

    public static Tween Follow(Path2D path, Action<System.Numerics.Vector2> set, double duration, Func<float, float>? ease = null)
    {
        BclCompat.ThrowIfNull(path);
        BclCompat.ThrowIfNull(set);
        return new Tween(duration, t => set(path.GetPointAtDistance(t * path.Length)), ease);
    }

    public static Tween Follow(Path3D path, Action<System.Numerics.Vector3> set, double duration, Func<float, float>? ease = null)
    {
        BclCompat.ThrowIfNull(path);
        BclCompat.ThrowIfNull(set);
        return new Tween(duration, t => set(path.GetPointAtDistance(t * path.Length)), ease);
    }

    public static Tween Follow(Curve curve, Action<float> set, double duration, Func<float, float>? ease = null)
    {
        BclCompat.ThrowIfNull(curve);
        BclCompat.ThrowIfNull(set);
        return new Tween(duration, t => set(curve.Evaluate(t == 1 ? curve.End :
            (float)(curve.Start + ((double)curve.End - curve.Start) * t))), ease);
    }

    public static Tween To<T>(T from, T to, Action<T> set, double duration, Func<T, T, float, T> interpolate, Func<float, float>? ease = null)
    {
        BclCompat.ThrowIfNull(set);
        BclCompat.ThrowIfNull(interpolate);
        return new Tween(duration, t => set(t == 0 ? from : t == 1 ? to : interpolate(from, to, t)), ease);
    }

    public static Tween To(float from, float to, Action<float> set, double duration, Func<float, float>? ease = null) =>
        To(from, to, set, duration, static (a, b, t) => a + (b - a) * t, ease);
    public static Tween To(Vector2 from, Vector2 to, Action<Vector2> set, double duration, Func<float, float>? ease = null) =>
        To(from, to, set, duration, static (a, b, t) => a + (b - a) * t, ease);
    public static Tween To(Vector3 from, Vector3 to, Action<Vector3> set, double duration, Func<float, float>? ease = null) =>
        To(from, to, set, duration, static (a, b, t) => a + (b - a) * t, ease);
    public static Tween To(System.Numerics.Vector2 from, System.Numerics.Vector2 to, Action<System.Numerics.Vector2> set, double duration, Func<float, float>? ease = null) =>
        To(from, to, set, duration, System.Numerics.Vector2.Lerp, ease);
    public static Tween To(System.Numerics.Vector3 from, System.Numerics.Vector3 to, Action<System.Numerics.Vector3> set, double duration, Func<float, float>? ease = null) =>
        To(from, to, set, duration, System.Numerics.Vector3.Lerp, ease);
    public static Tween To(Vector4 from, Vector4 to, Action<Vector4> set, double duration, Func<float, float>? ease = null) =>
        To(from, to, set, duration, Vector4.Lerp, ease);
    public static Tween To(Color from, Color to, Action<Color> set, double duration, Func<float, float>? ease = null) =>
        To(from, to, set, duration, static (a, b, t) =>
        {
            int Channel(int x, int y) => (int)Math.Clamp(MathF.Round(x + (y - x) * t), 0, 255);
            return new Color(Channel(a.Red, b.Red), Channel(a.Green, b.Green), Channel(a.Blue, b.Blue), Channel(a.Alpha, b.Alpha));
        }, ease);
}
