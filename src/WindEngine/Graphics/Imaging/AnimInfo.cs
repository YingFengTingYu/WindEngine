namespace WindEngine.Graphics.Imaging;

public enum AnimType { None, Once, PingPong, Loop }

/// <summary>Timing and cell order for an image grid. Call Compute after editing the sequence.</summary>
public sealed class AnimInfo
{
    public AnimType AnimType { get; set; }
    public int FrameDelay { get; set; } = 1;
    public int NumCels { get; private set; } = 1;
    public int TotalAnimTime { get; private set; } = 1;

    /// <summary>Optional explicit sequence. An empty list selects the natural or ping-pong order.</summary>
    public List<int> FrameMap { get; } = [];
    public List<int> PerFrameDelay { get; } = [];

    private int[] sequence = [];
    private int[] ends = [];
    private int delay = 1;
    private bool once;

    public void SetPerFrameDelay(int frame, int time)
    {
        if (frame < 0) return;
        while (PerFrameDelay.Count <= frame) PerFrameDelay.Add(0);
        PerFrameDelay[frame] = time;
    }

    public void Compute(int numCels, int beginFrameTime = 0, int endFrameTime = 0)
    {
        int cells = Math.Max(1, numCels);
        int[] frames = FrameMap.ToArray();
        if (frames.Length == 0 && AnimType == AnimType.PingPong && cells > 2)
        {
            frames = new int[checked(2 * (cells - 1))];
            for (int i = 0; i < frames.Length; i++)
                frames[i] = i < cells ? i : frames.Length - i;
        }

        int count = frames.Length == 0 ? cells : frames.Length;
        int step = Math.Max(1, FrameDelay);
        int[] deadlines = [];
        int duration = 0;
        if (PerFrameDelay.Count == 0 && beginFrameTime <= 0 && endFrameTime <= 0)
            duration = checked(count * step);
        else
        {
            deadlines = new int[count];
            for (int i = 0; i < count; i++)
            {
                int time = i < PerFrameDelay.Count ? PerFrameDelay[i] : 0;
                if (i == 0 && beginFrameTime > 0) time = beginFrameTime;
                if (i == count - 1 && endFrameTime > 0) time = endFrameTime;
                duration = checked(duration + (time > 0 ? time : step));
                deadlines[i] = duration;
            }
        }

        sequence = frames;
        ends = deadlines;
        delay = step;
        once = AnimType == AnimType.Once;
        NumCels = count;
        TotalAnimTime = duration;
    }

    public int GetPerFrameCel(int time)
    {
        if (time <= 0) return 0;
        if (time >= TotalAnimTime) return NumCels - 1;
        if (ends.Length == 0) return time / delay;
        int index = Array.BinarySearch(ends, time);
        return index >= 0 ? index + 1 : ~index;
    }

    public int GetCel(int time)
    {
        if (!once || time < TotalAnimTime)
        {
            time %= TotalAnimTime;
            if (time < 0) time += TotalAnimTime;
        }
        int index = GetPerFrameCel(time);
        return sequence.Length == 0 ? index : sequence[index];
    }
}
