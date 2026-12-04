using WindEngine.Mod;

internal static class Callbacks
{
    [ModCallback("evidence.varargs")]
    internal static int Varargs() => InteropContracts.Varargs();

    [ModCallback("evidence.isolation")]
    internal static void Isolation() => Program.Isolation();

    [ModCallback("evidence.collection")]
    internal static void Collection() => Program.Collection();

    [ModCallback("evidence.resolving")]
    internal static void Resolving()
    {
        Program.Resolving();
        Program.RecursiveResolving();
        Program.ResolverCollection();
    }

    [ModCallback("evidence.contexts")]
    internal static void Contexts()
    {
        Program.CompletedTaskCollection();
        Program.FromResultCollection();
        Program.TypedFromResultCollection();
        Program.FallbackBinding();
    }
}
