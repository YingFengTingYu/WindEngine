using Vec = System.Numerics.Vector2;

namespace WindEngine.Input;

[Flags]
public enum TouchGestureKind
{
    None = 0, Tap = 1, DoubleTap = 2, Hold = 4, Flick = 8, Pinch = 16, PinchComplete = 32
}

/// <summary>Positions are in logical game coordinates. Pinch deltas are per contact, flick Delta is units per second.</summary>
public readonly record struct TouchGesture(TouchGestureKind Kind, TimeSpan Timestamp, int Id, Vec Position,
    Vec Delta = default, int SecondId = -1, Vec SecondPosition = default, Vec SecondDelta = default);

public sealed class TouchGestures
{
    private const float TapRadius = 12f;
    private const double HoldSeconds = 0.6;
    private const double DoubleTapSeconds = 0.35;
    private const double FlickWindow = 0.12;
    private readonly Dictionary<int, Contact> contacts = new();
    private readonly Queue<TouchGesture> pending = new();
    private Contact first, second;
    private TouchGestureKind enabled;
    private double lastTapTime = double.NegativeInfinity;
    private Vec lastTapPosition;

    public TouchGestureKind Enabled
    {
        get => enabled;
        set
        {
            if (value == enabled) return;
            Reset();
            enabled = value;
        }
    }

    public bool TryRead(out TouchGesture gesture) => pending.TryDequeue(out gesture);

    internal void Reset()
    {
        contacts.Clear();
        first = second = null;
        lastTapTime = double.NegativeInfinity;
        pending.Clear();
    }

    internal void Advance(double time)
    {
        if (contacts.Count != 1 || (enabled & TouchGestureKind.Hold) == 0) return;
        foreach (var c in contacts.Values)
        {
            if (c.Single && !c.Traveled && !c.Held && time - c.StartTime >= HoldSeconds)
            {
                c.Held = true;
                Emit(TouchGestureKind.Hold, c.StartTime + HoldSeconds, c);
            }
        }
    }

    internal void ContactChanged(int id, InputTouchState state, Vec position, double time)
    {
        if (enabled == TouchGestureKind.None) return;
        if (state == InputTouchState.CanceledAll)
        {
            Reset();
            return;
        }
        if (state != InputTouchState.Invalid) Advance(time);
        if (state == InputTouchState.Pressed)
        {
            if (contacts.ContainsKey(id)) return;
            contacts.Add(id, new(id, position, time));
            if (contacts.Count >= 2)
            {
                lastTapTime = double.NegativeInfinity;
                foreach (var contact in contacts.Values) contact.Single = false;
                SelectPair();
            }
            return;
        }

        if (!contacts.TryGetValue(id, out var c)) return;
        if (state != InputTouchState.Invalid && c.Position != position)
        {
            Vec delta = position - c.Position;
            c.Move(position, time);
            if (second != null && (first == c || second == c))
                EmitPair(TouchGestureKind.Pinch, time, first == c ? delta : default, second == c ? delta : default);
        }
        if (state == InputTouchState.Moved) return;

        contacts.Remove(id);
        if (first == c || second == c)
        {
            if (state == InputTouchState.Released) EmitPair(TouchGestureKind.PinchComplete, time, default, default);
            first = second = null;
            SelectPair();
        }
        if (state != InputTouchState.Released || !c.Single || c.Held) return;
        if (!c.Traveled && time - c.StartTime < HoldSeconds)
        {
            bool twice = time - lastTapTime <= DoubleTapSeconds && Vec.DistanceSquared(position, lastTapPosition) <= 4 * TapRadius * TapRadius;
            Emit(twice && (enabled & TouchGestureKind.DoubleTap) != 0 ? TouchGestureKind.DoubleTap : TouchGestureKind.Tap, time, c);
            lastTapTime = twice ? double.NegativeInfinity : time;
            lastTapPosition = position;
        }
        else if (c.Traveled && time - c.LastMove <= FlickWindow && c.Velocity.LengthSquared() >= 400f * 400f)
        {
            Emit(TouchGestureKind.Flick, time, c, c.Velocity);
        }
    }

    private void SelectPair()
    {
        if (first != null || contacts.Count < 2) return;
        using var iter = contacts.Values.GetEnumerator();
        iter.MoveNext();
        first = iter.Current;
        iter.MoveNext();
        second = iter.Current;
    }

    private void EmitPair(TouchGestureKind kind, double time, Vec delta, Vec secondDelta)
    {
        if ((enabled & kind) != 0)
            pending.Enqueue(new(kind, TimeSpan.FromSeconds(time), first.Id, first.Position, delta, second.Id, second.Position, secondDelta));
    }

    private void Emit(TouchGestureKind kind, double time, Contact c, Vec delta = default)
    {
        if ((enabled & kind) != 0)
            pending.Enqueue(new(kind, TimeSpan.FromSeconds(time), c.Id, c.Position, delta));
    }

    private sealed class Contact(int id, Vec start, double time)
    {
        internal readonly int Id = id;
        internal readonly double StartTime = time;
        private readonly Vec origin = start;
        internal Vec Position = start, Velocity;
        internal double LastMove = time;
        internal bool Single = true, Held, Traveled;

        internal void Move(Vec next, double now)
        {
            double elapsed = now - LastMove;
            if (elapsed > 0) Velocity = (next - Position) / (float)Math.Max(0.001, elapsed);
            Position = next;
            LastMove = now;
            Traveled |= Vec.DistanceSquared(next, origin) > TapRadius * TapRadius;
        }
    }
}
