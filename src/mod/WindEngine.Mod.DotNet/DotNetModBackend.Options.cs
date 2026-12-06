using System.Net;

namespace WindEngine.Mod.DotNet
{
    public sealed partial class DotNetModBackend
    {
        /// <summary>Allows interpreted mod IL images and matching portable PDBs in guest assembly contexts. All contexts share the session's stream budget.</summary>
        public DotNetModBackend WithAssemblyStreams(int maximumAssemblies = 64, int maximumTotalBytes = 16 * 1024 * 1024)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumAssemblies);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumTotalBytes);
            return new(this, profile with { StreamImageCount = maximumAssemblies, StreamImageBytes = maximumTotalBytes });
        }

        /// <summary>Routes mod output to game-owned writers. Each session can independently redirect its streams.</summary>
        public DotNetModBackend WithConsole(TextWriter output, TextWriter error)
        {
            ArgumentNullException.ThrowIfNull(output);
            ArgumentNullException.ThrowIfNull(error);
            return new(this, profile with { StandardOutput = TextWriter.Synchronized(output), StandardError = TextWriter.Synchronized(error) });
        }

        /// <summary>Exposes the given virtual console dimensions to mods on this backend.</summary>
        public DotNetModBackend WithConsoleWindow(int width, int height)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
            return new(this, profile with { ConsoleWindow = (width, height) });
        }

        /// <summary>Mounts this mod's non-DLL resources at /package and a private, writable in-memory directory at /tmp.</summary>
        public DotNetModBackend WithPackageFileSystem() => new(this, profile with { PackageFileSystem = true });

        /// <summary>Also mounts game-supplied read-only files, including DLL images which are only data until explicitly loaded.</summary>
        public DotNetModBackend WithPackageFileSystem(ModPackage resources) =>
            new(this, profile with { PackageFileSystem = true, MountedResources = Files(resources ?? throw new ArgumentNullException(nameof(resources))) });

        /// <summary>Allows a mod to listen on the specified loopback endpoints. Grant port zero to allow an OS-assigned port.</summary>
        /// <remarks>Each session can own up to 256 listener sockets, accepted clients, and reserved accepts combined.</remarks>
        public DotNetModBackend WithLoopbackTcpListeners(params IPEndPoint[] allowedEndpoints)
        {
            ArgumentNullException.ThrowIfNull(allowedEndpoints);
            var endpoints = new IPEndPoint[allowedEndpoints.Length];
            for (int i = 0; i < endpoints.Length; i++)
            {
                var endpoint = allowedEndpoints[i];
                ArgumentNullException.ThrowIfNull(endpoint, nameof(allowedEndpoints));
                var address = ManagedBcl.CopyIpAddress(endpoint.Address);
                if (!IPAddress.IsLoopback(address))
                {
                    throw new ArgumentException("TCP listener endpoints must have a loopback address.", nameof(allowedEndpoints));
                }

                endpoints[i] = new IPEndPoint(address, endpoint.Port);
            }

            return new(this, profile with { LoopbackTcpEndpoints = endpoints });
        }

        /// <summary>Allows managed mods on this backend to request garbage collection of the game process.</summary>
        public DotNetModBackend WithExplicitGarbageCollection() =>
            new(this, profile with { AllowExplicitCollection = true });

        /// <summary>Uses invariant formatting, ordinal collation and only the invariant culture in this backend's sessions.</summary>
        public DotNetModBackend WithInvariantGlobalization() => new(this, profile with { InvariantGlobalization = true });

        /// <summary>Uses legacy Mono semantics for managed mods that target its class library and interpreter.</summary>
        public DotNetModBackend WithMonoCompatibility() => new(this, profile with { MonoCompatibility = true });

        /// <summary>Supplies initial AppContext switches. Each mod session can update its own copy.</summary>
        public DotNetModBackend WithAppContextSwitches(IReadOnlyDictionary<string, bool> switches)
        {
            ArgumentNullException.ThrowIfNull(switches);
            var copy = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (var (key, value) in switches)
            {
                ArgumentException.ThrowIfNullOrEmpty(key);
                copy.Add(key, value);
            }
            return new(this, profile with { AppSwitches = copy });
        }

        /// <summary>Grants read access to OS / processor information. Personal identifiers require a separate opt-in.</summary>
        public DotNetModBackend WithSystemInformation(bool includeUserAndMachineNames = false) =>
            new(this, profile with { SystemInformation = true, UserAndMachineNames = includeUserAndMachineNames });

        /// <summary>Sets the program name and argument vector seen by the mod. By default it sees its package entry name.</summary>
        public DotNetModBackend WithCommandLine(string program, params string[] arguments)
        {
            ArgumentException.ThrowIfNullOrEmpty(program);
            ArgumentNullException.ThrowIfNull(arguments);
            if (arguments.Any(a => a == null))
            {
                throw new ArgumentException("Mod arguments must be strings.", nameof(arguments));
            }

            return new(this, profile with { CommandLine = [program, .. arguments] });
        }

        /// <summary>Seeds a private environment table for each mod. A guest can update its own copy.</summary>
        public DotNetModBackend WithEnvironmentVariables(IReadOnlyDictionary<string, string> variables)
        {
            ArgumentNullException.ThrowIfNull(variables);
            var snapshot = new Dictionary<string, string>(ManagedVm.EnvironmentKeyComparer);
            foreach (var (key, value) in variables)
            {
                ManagedVm.ValidateEnvironmentKey(key);
                ArgumentNullException.ThrowIfNull(value);
                snapshot.Add(key, value);
            }
            return new(this, profile with { Variables = snapshot });
        }
    }
}
