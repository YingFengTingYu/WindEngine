using WindEngine.App.Storage;
using WindEngine.Resources;

internal static class PublicContractTests
{
    public static void Run()
    {
        var store = new KeyValueUserData(new TestRegistry());
        store.Write("slot", [7]);
        if (store.Read("slot") is not [7]) throw new Exception("Stored bytes did not round-trip.");

        var rejected = new KeyValueUserData(new TestRegistry { CanCommit = false });
        bool failed = false;
        try { rejected.Write("slot", [1]); }
        catch (IOException) { failed = true; }
        if (!failed) throw new Exception("Failed commit was reported as a successful save.");

        var directory = Directory.CreateTempSubdirectory();
        try
        {
            KeyValueUserData Reopen() => new(new UserDataRegistry(new DirectoryUserData(directory.FullName)));
            Reopen().Write("slot", [0, 128, 255]);
            Reopen().Write("empty", []);
            var reopened = Reopen();
            if (reopened.Read("slot") is not [0, 128, 255] || reopened.Read("empty") is not [] ||
                reopened.Read("missing") != null) throw new Exception("Reopened slots were not preserved.");
        }
        finally { directory.Delete(true); }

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
