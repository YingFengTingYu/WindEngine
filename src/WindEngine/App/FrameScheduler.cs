namespace WindEngine.App
{
    public sealed class FrameScheduler
    {
        private TimeSpan accumulated;
        private bool advancing;
        internal int FixedRate => Fixed ? options.UpdatesPerSecond : 0;
        internal bool Fixed => options.IsFixedTimeStep;
        internal long TotalUpdates { get; private set; }
        internal TimeSpan UntilUpdate => accumulated >= Step ? TimeSpan.Zero : Step - accumulated;
        private readonly FrameScheduleOptions options;
        public TimeSpan DroppedTime { get; private set; }
        public TimeSpan Step { get; }
        public int MaxUpdatesPerFrame { get; }
        public double Interpolation => Math.Clamp(this.accumulated.TotalSeconds / Step.TotalSeconds, 0, 1);

        public FrameScheduler(int updatesPerSecond = 60, int maxUpdatesPerFrame = 8) : this(new FrameScheduleOptions { UpdatesPerSecond = updatesPerSecond, MaxUpdatesPerFrame = maxUpdatesPerFrame })
        {
        }

        public FrameScheduler(FrameScheduleOptions options)
        {
            BclCompat.ThrowIfNull(options);
            int updatesPerSecond = options.UpdatesPerSecond;
            int maxUpdatesPerFrame = options.MaxUpdatesPerFrame;
            if (updatesPerSecond < 1 || updatesPerSecond > 1000)
            {
                throw new ArgumentOutOfRangeException(nameof(updatesPerSecond));
            }

            if (maxUpdatesPerFrame < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxUpdatesPerFrame));
            }

            Step = TimeSpan.FromSeconds(1d / updatesPerSecond);
            MaxUpdatesPerFrame = maxUpdatesPerFrame;
            if (options.MaxElapsedTime is { } limit && limit <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(options));
            }

            this.options = options;
        }

        public void Advance(TimeSpan elapsed, Action<TimeSpan> update)
        {
            if (elapsed < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(elapsed));
            }

            BclCompat.ThrowIfNull(update);
            if (advancing) throw new InvalidOperationException("Frame scheduling cannot reenter an update.");
            advancing = true;
            try { AdvanceCore(elapsed, update); }
            finally { advancing = false; }
        }

        private void AdvanceCore(TimeSpan elapsed, Action<TimeSpan> update)
        {
            if (options.MaxElapsedTime is { } limit && elapsed > limit)
            {
                DroppedTime += elapsed - limit;
                elapsed = limit;
            }

            if (!options.IsFixedTimeStep)
            {
                ++TotalUpdates;
                update(elapsed);
                return;
            }

            this.accumulated += elapsed;
            int count = 0;
            while (this.accumulated >= Step && count++ < MaxUpdatesPerFrame)
            {
                this.accumulated -= Step;
                ++TotalUpdates;
                update(Step);
            }

            if (options.DiscardBacklog && this.accumulated >= Step)
            {
                TimeSpan remainder = TimeSpan.FromTicks(this.accumulated.Ticks % Step.Ticks);
                DroppedTime += accumulated - remainder;
                this.accumulated = remainder;
            }
        }

        public void Reset() => this.accumulated = TimeSpan.Zero;
    }
}
