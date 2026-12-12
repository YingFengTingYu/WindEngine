using WindEngine.Display;
using Matrix = System.Numerics.Matrix3x2;

namespace WindEngine.Input;

/// <summary>Maps platform capture times to the viewport, scene coordinates and gesture clock of that sample.</summary>
internal sealed class PointerTimeline(TimeProvider clock)
{
    private readonly List<(long End, Viewport Viewport, Matrix Transform)> history = new();
    private long frameStart = clock.GetTimestamp();
    private double frameTime, lastTouch;
    public Matrix Transform { get; private set; } = Matrix.Identity;

    public void StartFrame(double time)
    {
        frameStart = clock.GetTimestamp();
        frameTime = time;
    }

    public double TouchTime(long timestamp, bool betweenFrames)
    {
        // Synchronous IME flushes can deliver edges between two polls. Anchor them to the last
        // frame, preserving their intervals without advancing the application's simulation.
        double sample = timestamp == 0 ? frameTime : frameTime + clock.GetElapsedTime(frameStart, timestamp).TotalSeconds;
        return lastTouch = Math.Max(lastTouch, betweenFrames ? sample : Math.Min(frameTime, sample));
    }

    public void Reset(double time)
    {
        StartFrame(time);
        lastTouch = time;
        history.Clear();
    }

    public void SetTransform(Matrix value, Viewport current, bool ordered)
    {
        if (value == Transform) return;
        if (!Matrix.Invert(value, out var inverse) || !float.IsFinite(inverse.M11) || !float.IsFinite(inverse.M12) ||
            !float.IsFinite(inverse.M21) || !float.IsFinite(inverse.M22) || !float.IsFinite(inverse.M31) || !float.IsFinite(inverse.M32))
            throw new ArgumentException("The pointer transform must be finite and invertible.", nameof(value));
        if (ordered) Record(current);
        Transform = value;
    }

    public void Record(Viewport previous) => history.Add((clock.GetTimestamp(), previous, Transform));
    public void ClearHistory() => history.Clear();

    public InputEvent Project(InputEvent input, Viewport current)
    {
        if (input.Viewport != null) return input;
        if (input.EnqueueTimestamp != 0)
            foreach (var entry in history)
                if (input.EnqueueTimestamp < entry.End) return input.Project(entry.Viewport, entry.Transform);
        return input.Project(current, Transform);
    }
}
