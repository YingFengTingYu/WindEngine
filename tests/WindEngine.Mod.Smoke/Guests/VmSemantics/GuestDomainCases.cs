using WindEngine.Mod;

namespace VmSemantics
{
    public static class GuestDomainCases
    {
        private sealed class Box<T> { }
        private const string Key = "WindEngine.Mod.Smoke.DomainIsolation";

        public static int Validate()
        {
            var domain = AppDomain.CurrentDomain;
            var previous = domain.GetData(Key);
            try
            {
                domain.SetData(Key, 27);
                var type = typeof(Box<int[]>[,]);
                if (Type.GetType(type.AssemblyQualifiedName!, true) != type
                    || Type.GetType("vmsemantics.guestdomaincases", true, true) != typeof(GuestDomainCases)
                    || Type.GetType("System.Int32") != typeof(int)
                    || Type.GetType("VmSemantics.MissingDomainType") != null)
                {
                    throw new Exception("Scoped type-name lookup");
                }

                try { _ = Type.GetType("VmSemantics.MissingDomainType", true); throw new Exception("Missing type did not throw."); }
                catch (TypeLoadException) { }
                return (int)domain.GetData(Key)!;
            }
            finally { domain.SetData(Key, previous); }
        }

        // The desktop probe loads two copies of this DLL in distinct sessions. Each package
        // contains a different assembly with exactly the same identity.
        public static int Isolation(int input)
        {
            var domain = AppDomain.CurrentDomain;
            var side = (string)ModApi.Call("domain.id")!;
            var other = side == "First" ? "Second" : "First";
            var name = "DomainFixtures." + side;
            if (domain.GetAssemblies().Length != 3 || domain.Load("DomainPrivate").GetType(name, true) != Type.GetType(name + ", DomainPrivate", true)
                || domain.Load("Peer" + side).GetName().Name != "Peer" + side
                || Type.GetType("DomainFixtures." + other + ", DomainPrivate") != null
                || Type.GetType("DomainFixtures.Marker, Peer" + other) != null
                || Type.GetType("WindEngine.Mod.ModSession, WindEngine.Mod") != null)
            {
                throw new Exception("A mod resolved a type or assembly outside its package.");
            }

            // A catalog descriptor is visible to mods. Invocation of its filesystem operations
            // is covered separately by the default and package-filesystem policy tests.
            if (Type.GetType("System.IO.File, System.Private.CoreLib") != typeof(System.IO.File))
                throw new Exception("The framework type did not resolve to its catalog definition.");

            var impostor = Type.GetType("System.Int32, DomainPrivate", true)!;
            if (typeof(Math).GetMethod(nameof(Math.Abs), [impostor]) != null ||
                Type.GetType("System.Guid, DomainPrivate", true)!.GetMethod("TryParse") != null)
            {
                throw new Exception("A private type name acquired a framework binding.");
            }

            try { _ = domain.Load("Peer" + other); throw new Exception("Cross-package assembly load."); }
            catch (FileNotFoundException) { }
            try { _ = domain.Load("DomainPrivate, Version=9.0.0.0"); throw new Exception("Version mismatch was ignored."); }
            catch (FileNotFoundException) { }
            ModApi.Call("domain.record", domain.GetData(Key));
            domain.SetData(Key, input);
            return (int)ModApi.Proceed()!;
        }
    }
}
