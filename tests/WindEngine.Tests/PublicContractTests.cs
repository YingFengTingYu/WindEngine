using WindEngine.App.Storage;
using WindEngine.Resources;

internal static class PublicContractTests
{
    public static void Run()
    {
        var store = new KeyValueUserData(new TestRegistry());
        store.Write("slot", [7]);
        if (store.Read("slot") is not [7]) throw new Exception("Stored bytes did not round-trip.");

        using var manager = new ResourceManager();
        using var bindings = new ResourceBindings(manager.CreateView(lifetime: new BrokenLifetime()));
        var next = manager.CreateView();
        try { bindings.Apply(next); throw new Exception("Missing cleanup failure."); }
        catch (ResourceBindingCleanupException) when (bindings.Current == next) { }
    }

    private sealed class BrokenLifetime : IDisposable
    {
        public void Dispose() => throw new IOException("old view");
    }
}
