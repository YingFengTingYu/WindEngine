namespace WindEngine.Animation;

public enum LoopType { Restart, Yoyo }

/// <summary>One playback cursor. Update manually or play through a TweenPlayer, never from Draw.</summary>
public sealed class TweenSequence : IDisposable
{
    private readonly List<(double Start, Tween Track)> tracks = new();
    private readonly List<(double Time, Action Callback)> markers = new();
    private double lastStart, speed = 1;
    private int loops = 1, pass, revision;
    private LoopType loop;
    private bool started, enter = true, updating;
    private Action? completed;
    internal TweenPlayer? Owner { get; set; }
    public bool IsPaused { get; private set; }
    public bool IsComplete { get; private set; }
    public bool IsCancelled { get; private set; }
    public bool IsReversed { get; private set; }
    /// <summary>Duration and position refer to a single pass, in seconds.</summary>
    public double Duration { get; private set; }
    public double Position { get; private set; }
    public double Speed
    {
        get => speed;
        set { Tween.CheckTime(value); speed = value; }
    }

    private void Editing()
    {
        BclCompat.ThrowIfDisposed(IsCancelled, this);
        if (started) throw new InvalidOperationException("A playing sequence cannot be edited.");
    }

    public TweenSequence Append(Tween track) => Insert(Duration, track);
    public TweenSequence Join(Tween track) => Insert(lastStart, track);
    public TweenSequence Insert(double start, Tween track)
    {
        Editing();
        BclCompat.ThrowIfNull(track);
        Tween.CheckTime(start);
        Tween.CheckTime(start + track.Duration);
        int index = tracks.FindLastIndex(x => x.Start <= start) + 1;
        tracks.Insert(index, (start, track));
        lastStart = start;
        Duration = Math.Max(Duration, start + track.Duration);
        return this;
    }

    public TweenSequence AppendInterval(double seconds)
    {
        Editing();
        Tween.CheckTime(seconds);
        Tween.CheckTime(Duration + seconds);
        lastStart = Duration;
        Duration += seconds;
        return this;
    }

    public TweenSequence AppendCallback(Action callback) => At(Duration, callback);
    public TweenSequence At(double time, Action callback)
    {
        Editing();
        Tween.CheckTime(time);
        BclCompat.ThrowIfNull(callback);
        markers.Insert(markers.FindLastIndex(x => x.Time <= time) + 1, (time, callback));
        Duration = Math.Max(Duration, time);
        return this;
    }

    /// <param name="count">Total passes including the first, or -1 to repeat indefinitely.</param>
    /// <param name="type">Whether to restart or alternate direction.</param>
    public TweenSequence SetLoops(int count, LoopType type = LoopType.Restart)
    {
        Editing();
        if (count == 0 || count < -1 || !BclCompat.IsEnumDefined(type)) throw new ArgumentOutOfRangeException(nameof(count));
        loops = count;
        loop = type;
        return this;
    }

    public TweenSequence OnComplete(Action action)
    {
        Editing();
        BclCompat.ThrowIfNull(action);
        completed += action;
        return this;
    }

    public void Pause() { IsPaused = true; revision++; }
    public void Resume() => IsPaused = false;
    public void Reverse()
    {
        if (!started) Position = IsReversed ? 0 : Duration;
        IsReversed = !IsReversed;
        if (IsComplete) { IsComplete = false; pass = 0; }
        revision++;
    }

    /// <summary>Move inside this pass without posting markers or completion events.</summary>
    public void Seek(double seconds)
    {
        BclCompat.ThrowIfDisposed(IsCancelled, this);
        Tween.CheckTime(seconds);
        started = true;
        IsComplete = enter = false;
        revision++;
        Sample(Math.Min(seconds, Duration), restore: true);
    }

    private void Sample(double time, bool restore = false)
    {
        double previous = Position;
        Position = time;
        // Only undo keys crossed on the way back. A seek reconstructs the whole pose.
        if (restore || time < previous)
            for (int i = tracks.Count - 1; i >= 0 && tracks[i].Start > time; i--)
                if (restore || tracks[i].Start <= previous) tracks[i].Track.Rewind();
        foreach (var (start, track) in tracks)
        {
            if (start > time) break;
            track.Sample(time - start);
        }
    }

    private bool Advance(double to)
    {
        int stamp = revision;
        double from = Position;
        bool includeStart = enter;
        enter = false;
        for (int i = 0; i < markers.Count; i++)
        {
            var (time, callback) = markers[IsReversed ? markers.Count - i - 1 : i];
            if (IsReversed ? time < to : time > to) break;
            if ((IsReversed ? time > from : time < from) || time == from && !includeStart) continue;
            Sample(time);
            if (stamp != revision) return false;
            callback();
            if (stamp != revision) return false;
        }
        Sample(to);
        return stamp == revision;
    }

    public void Update(double deltaSeconds)
    {
        Tween.CheckTime(deltaSeconds);
        if (IsPaused || IsComplete || IsCancelled || speed == 0) return;
        if (updating) throw new InvalidOperationException("Recursive sequence update.");
        if (Duration == 0 && loops != 1) throw new InvalidOperationException("A repeating sequence needs a duration.");
        double left = deltaSeconds * speed;
        Tween.CheckTime(left);
        updating = started = true;
        try
        {
            do
            {
                double distance = IsReversed ? Position : Duration - Position;
                bool finish = left >= distance || distance - left <= 1e-12 * Duration;
                double next = finish ? (IsReversed ? 0 : Duration) : Position + (IsReversed ? -left : left);
                if (!Advance(next) || !finish) return;
                if (loops != -1 && ++pass >= loops)
                {
                    IsComplete = true;
                    completed?.Invoke();
                    return;
                }
                if (loops == -1 && distance == Duration && left - distance == left)
                    throw new ArgumentOutOfRangeException(nameof(deltaSeconds), "Time step cannot represent a single loop.");
                left -= distance;
                if (loop == LoopType.Yoyo) IsReversed = !IsReversed;
                else
                {
                    enter = true;
                    Sample(IsReversed ? Duration : 0);
                }
            } while (left > 0);
        }
        finally { updating = false; }
    }

    public void Cancel() { IsCancelled = true; revision++; }
    public void Dispose() => Cancel();
}

/// <summary>Instance-owned playback. New sequences scheduled by callbacks start on the next tick.</summary>
public sealed class TweenPlayer
{
    private readonly List<TweenSequence> active = new();
    private bool ticking;

    public TweenSequence Play(TweenSequence sequence)
    {
        BclCompat.ThrowIfNull(sequence);
        if (sequence.Owner != null || sequence.IsComplete || sequence.IsCancelled)
            throw new InvalidOperationException("Sequence already scheduled or finished.");
        sequence.Owner = this;
        active.Add(sequence);
        return sequence;
    }

    public void Update(double seconds)
    {
        Tween.CheckTime(seconds);
        if (ticking) throw new InvalidOperationException("Recursive player update.");
        ticking = true;
        try
        {
            int count = active.Count;
            for (int i = 0; i < count; i++) active[i].Update(seconds);
        }
        finally
        {
            ticking = false;
            active.RemoveAll(static item =>
            {
                if (!item.IsComplete && !item.IsCancelled) return false;
                item.Owner = null;
                return true;
            });
        }
    }

    public void CancelAll()
    {
        foreach (var item in active) { item.Cancel(); item.Owner = null; }
        if (!ticking) active.Clear();
    }
}
