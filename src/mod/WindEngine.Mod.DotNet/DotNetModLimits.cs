namespace WindEngine.Mod.DotNet
{
    /// <summary>Per outermost call into the IL interpreter. The game chooses the budget for its mod sessions.</summary>
    public sealed class DotNetModLimits
    {
        public static DotNetModLimits Default { get; } = new(1_000_000, ModContext.ExecutionTimeout);

        public DotNetModLimits(long maximumInstructions, TimeSpan maximumDuration)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumInstructions);
            if (maximumDuration <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumDuration));
            }

            MaximumInstructions = maximumInstructions;
            MaximumDuration = maximumDuration;
        }

        public long MaximumInstructions { get; }
        public TimeSpan MaximumDuration { get; }
    }
}
