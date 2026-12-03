using System;
using System.Reflection;

namespace Fixture
{
    public static class Manifest
    {
        public static int Main(string[] args)
        {
            try
            {
                switch (args[0])
                {
                    case nameof(ManifestOnly): ManifestOnly(); break;
                    case nameof(ManifestType): ManifestType(); break;
                    case nameof(LinkedLookup): LinkedLookup(); break;
                    case nameof(LinkedCall): LinkedCall(); break;
                    case nameof(GetModules): GetModules(); break;
                    case nameof(GetTypes): GetTypes(); break;
                    case nameof(LinkedResources): LinkedResources(); break;
                    default: throw new ArgumentException(args[0]);
                }
                return 0;
            }
            catch (Exception error)
            {
                Console.WriteLine(error.GetType().FullName + " " + error.Message);
                return 1;
            }
        }

        public static void ManifestOnly() => Console.WriteLine(42);

        public static void ManifestType() =>
            Console.WriteLine(typeof(Manifest).Assembly.GetType("Fixture.Manifest", true).FullName);

        public static void LinkedLookup() =>
            Console.WriteLine(typeof(Manifest).Assembly.GetType("Fixture.LinkedWidget", true).FullName);

        public static void LinkedCall() => Console.WriteLine(new LinkedWidget(41).Read());

        public static void GetModules() => Console.WriteLine(typeof(Manifest).Assembly.GetModules().Length);

        public static void GetTypes()
        {
            bool manifest = false;
            bool linked = false;
            foreach (var type in typeof(Manifest).Assembly.GetTypes())
            {
                manifest |= type.FullName == "Fixture.Manifest";
                linked |= type.FullName == "Fixture.LinkedWidget";
            }
            Console.WriteLine("manifest=" + manifest + " linked=" + linked);
        }

        public static void LinkedResources()
        {
            var assembly = typeof(Manifest).Assembly;
            VerifyResource(assembly, "ShortPayload", "alpha");
            VerifyResource(assembly, "LongPayload", "a longer second value");
            VerifyResource(assembly, "EmptyPayload", "");
            Console.WriteLine("linked resources verified");
        }

        private static void VerifyResource(Assembly assembly, string name, string expected)
        {
            var info = assembly.GetManifestResourceInfo(name);
            if (info == null || info.FileName != "LinkedWidget.netmodule" || info.ReferencedAssembly != null ||
                info.ResourceLocation != ResourceLocation.Embedded)
            {
                throw new InvalidOperationException("Unexpected resource info for " + name);
            }

            using (var stream = assembly.GetManifestResourceStream(name))
            {
                if (stream == null || stream.CanWrite || stream.Length != expected.Length || stream.Position != 0)
                {
                    throw new InvalidOperationException("Unexpected resource stream for " + name);
                }
                foreach (char value in expected)
                {
                    if (stream.ReadByte() != value)
                    {
                        throw new InvalidOperationException("Unexpected resource content for " + name);
                    }
                }
                if (stream.ReadByte() != -1)
                {
                    throw new InvalidOperationException("Unexpected extra resource content for " + name);
                }
            }
        }
    }
}
