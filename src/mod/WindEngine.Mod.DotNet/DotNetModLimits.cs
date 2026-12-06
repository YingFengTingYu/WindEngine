namespace WindEngine.Mod.DotNet
{
    /// <summary>Per outermost call into the IL interpreter. The game chooses the budget for its mod sessions.</summary>
    public sealed class DotNetModLimits
    {
        private const int DefaultCallDepth = 256;
        internal IlLimits Core { get; }

        public static DotNetModLimits Default { get; } = new(1_000_000, ModContext.ExecutionTimeout);

        public DotNetModLimits(long maximumInstructions, TimeSpan maximumDuration)
            : this(maximumInstructions, maximumDuration, DefaultCallDepth)
        {
        }

        public DotNetModLimits(long maximumInstructions, TimeSpan maximumDuration, int maximumCallDepth)
        {
            Core = new IlLimits(maximumInstructions, maximumDuration, maximumCallDepth);
        }

        public long MaximumInstructions => Core.MaximumInstructions;
        public TimeSpan MaximumDuration => Core.MaximumDuration;

        /// <summary>Maximum nested guest calls. A host with insufficient execution stack may stop a call earlier.</summary>
        public int MaximumCallDepth => Core.MaximumCallDepth;
    }
}
