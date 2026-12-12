namespace WindEngine.App
{
    /// <summary>Desktop presentation policy. A zero foreground limit leaves pacing to the display.</summary>
    public sealed record FramePacingOptions(int MaxFramesPerSecond = 60, int InactiveFramesPerSecond = 15, bool VerticalSync = true)
    {
        public void Validate()
        {
            if (MaxFramesPerSecond is < 0 or > 1000 || InactiveFramesPerSecond is < 1 or > 1000)
            {
                throw new ArgumentOutOfRangeException(nameof(MaxFramesPerSecond), "Foreground rate must be 0–1000; inactive rate must be 1–1000.");
            }
        }

        public TimeSpan GetInterval(bool active)
        {
            Validate();
            int rate = active ? MaxFramesPerSecond : InactiveFramesPerSecond;
            return rate == 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(1d / rate);
        }
    }

    /// <summary>Simulation steps, independent of rendering and vertical synchronization.</summary>
    public sealed record FrameScheduleOptions
    {
        /// <summary>When false, deliver one clamped, variable-length update per frame, with no interpolation.</summary>
        public bool IsFixedTimeStep { get; init; } = true;
        public int UpdatesPerSecond { get; init; } = 60;
        public int MaxUpdatesPerFrame { get; init; } = 8;
        public TimeSpan? MaxElapsedTime { get; init; } = TimeSpan.FromMilliseconds(250);
        public bool DiscardBacklog { get; init; } = true;
    }
}
