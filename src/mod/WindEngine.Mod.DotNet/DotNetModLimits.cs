namespace WindEngine.Mod.DotNet
{
    /// <summary>Per outermost call into the IL interpreter. The game chooses the budget for its mod sessions.</summary>
    public sealed class DotNetModLimits
    {
        private const int DefaultCallDepth = 256;
        private const int HighestCallDepth = 512;

        public static DotNetModLimits Default { get; } = new(1_000_000, ModContext.ExecutionTimeout);

        public DotNetModLimits(long maximumInstructions, TimeSpan maximumDuration)
            : this(maximumInstructions, maximumDuration, DefaultCallDepth)
        {
        }

        public DotNetModLimits(long maximumInstructions, TimeSpan maximumDuration, int maximumCallDepth)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumInstructions);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumCallDepth);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumCallDepth, HighestCallDepth);
            if (maximumDuration <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumDuration));
            }

            MaximumInstructions = maximumInstructions;
            MaximumDuration = maximumDuration;
            MaximumCallDepth = maximumCallDepth;
        }

        public long MaximumInstructions { get; }
        public TimeSpan MaximumDuration { get; }

        /// <summary>Maximum nested guest calls. A host with insufficient execution stack may stop a call earlier.</summary>
        public int MaximumCallDepth { get; }
    }
}
