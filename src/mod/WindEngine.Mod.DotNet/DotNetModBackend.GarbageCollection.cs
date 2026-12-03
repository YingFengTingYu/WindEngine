namespace WindEngine.Mod.DotNet
{
    internal sealed partial record DotNetModProfile
    {
        public bool AllowExplicitCollection { get; init; }
    }

    public sealed partial class DotNetModBackend
    {
        /// <summary>Allows managed mods on this backend to request garbage collection of the game process.</summary>
        public DotNetModBackend WithExplicitGarbageCollection() =>
            new(this, profile with { AllowExplicitCollection = true });
    }
}
