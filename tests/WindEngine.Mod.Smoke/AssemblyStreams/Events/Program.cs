using System.Reflection;
using System.Runtime.Loader;
using AssemblyStreamTests;

public static class Program
{
    public static void Main()
    {
        var domain = AppDomain.CurrentDomain;
        int count = 0;
        Assembly? reported = null;
        void Loaded(object? sender, AssemblyLoadEventArgs args)
        {
            if (args.LoadedAssembly.GetName().Name != "StreamFixture")
            {
                return;
            }

            if (!ReferenceEquals(sender, domain))
            {
                throw new InvalidOperationException("Foreign event sender.");
            }

            reported = args.LoadedAssembly;
            count++;
            throw new InvalidOperationException("A failing load subscriber must not prevent admission.");
        }

        domain.AssemblyLoad += Loaded;
        try
        {
            using var pastEnd = new MemoryStream(Data.Fixture());
            pastEnd.Position = pastEnd.Length + 1;
            try { AssemblyLoadContext.Default.LoadFromStream(pastEnd); throw new Exception("Past-end stream accepted."); }
            catch (BadImageFormatException) { }

            using var first = new MemoryStream(Data.Fixture());
            using var second = new MemoryStream(Data.Fixture());
            int filters = 0;
            Assembly loaded;
            try { loaded = AssemblyLoadContext.Default.LoadFromStream(first); }
            catch (Exception) when (++filters > 0) { throw; }
            if (filters != 0)
            {
                throw new InvalidOperationException("A subscriber exception escaped into caller filters.");
            }

            if (!ReferenceEquals(reported, loaded) || !ReferenceEquals(loaded, AssemblyLoadContext.Default.LoadFromStream(second)) || count != 1 ||
                            loaded.Location != "" || loaded.ManifestModule.FullyQualifiedName != "<Unknown>")
            {
                throw new InvalidOperationException("A stream image must raise exactly one assembly-load event.");
            }
        }
        finally { domain.AssemblyLoad -= Loaded; }
    }
}
