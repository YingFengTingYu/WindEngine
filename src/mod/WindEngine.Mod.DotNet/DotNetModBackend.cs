namespace WindEngine.Mod.DotNet
{
    /// <summary>Interprets the entry DLL and its private managed dependencies from the mod package.</summary>
    public sealed partial class DotNetModBackend : IModBackend
    {
        private readonly Dictionary<ImportSymbol, DotNetModImport> imports = [];
        private readonly DotNetModLimits limits;
        private readonly RuntimeProfile profile = new();
        private readonly bool optionalPInvokes;

        public DotNetModBackend() : this(DotNetModLimits.Default, []) { }

        public DotNetModBackend(params DotNetModImport[] imports) : this(DotNetModLimits.Default, imports) { }

        public DotNetModBackend(DotNetModLimits limits, params DotNetModImport[] imports)
        {
            ArgumentNullException.ThrowIfNull(limits);
            ArgumentNullException.ThrowIfNull(imports);
            this.limits = limits;
            foreach (var import in imports)
            {
                ArgumentNullException.ThrowIfNull(import);
                if (!this.imports.TryAdd(import.Key, import))
                {
                    throw new ArgumentException($"Duplicate guest import '{import.Key}'.", nameof(imports));
                }
            }
        }

        private DotNetModBackend(DotNetModBackend previous, RuntimeProfile profile, bool? optionalPInvokes = null)
        {
            imports = previous.imports;
            limits = previous.limits;
            this.profile = profile;
            this.optionalPInvokes = optionalPInvokes ?? previous.optionalPInvokes;
        }

        /// <summary>Lets guest code catch PlatformNotSupportedException when an otherwise mappable P/Invoke has no game binding.</summary>
        public DotNetModBackend WithOptionalPInvokes() => new(this, profile, optionalPInvokes: true);

        /// <summary>Includes type layout metadata in typed custom attribute queries, as LeanCLR's CoreCLR profile does.</summary>
        public DotNetModBackend WithLayoutPseudoAttributes() => new(this, profile with { LayoutPseudoAttributes = true });

        /// <summary>Adds game-supplied IL libraries to this backend's mod profile. Each session gets independent static storage.</summary>
        public DotNetModBackend WithLibraries(params ModPackage[] libraries)
        {
            ArgumentNullException.ThrowIfNull(libraries);
            foreach (var library in libraries)
            {
                ArgumentNullException.ThrowIfNull(library);
            }

            return new DotNetModBackend(this, profile with { Libraries = [.. profile.Libraries, .. libraries.Select(Files)] });
        }

        private static IlPackage Files(ModPackage package) => new(package.EntryPoint, package.Paths, package.ReadBytes);

        public static string? GetGuestStackTrace(Exception error) => IlSession.GetGuestStackTrace(error);

        public IDisposable Load(ModContext context, ModPackage package)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(package);
            var vm = new ModVm(context, imports, limits.Core, profile, optionalPInvokes);
            try
            {
                vm.Load(Files(package), profile.Libraries);
                return vm;
            }
            catch
            {
                vm.Dispose();
                throw;
            }
        }
    }
}
