namespace WindEngine.Resources
{
    public readonly record struct ResourceId
    {
        public string Package { get; }
        public string Name { get; }

        public ResourceId(string package, string name)
        {
            Validate(package, nameof(package));
            Validate(name, nameof(name));
            Package = package;
            Name = name;
        }

        private static void Validate(string value, string parameter)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Contains(':') || value != value.Trim())
            {
                throw new ArgumentException("Resource identity segments must be nonempty and cannot contain ':' or surrounding whitespace.", parameter);
            }
        }

        public static ResourceId Resolve(string package, string address)
        {
            ArgumentNullException.ThrowIfNull(address);
            return address.Contains(':') ? Parse(address) : new ResourceId(package, address);
        }

        public static ResourceId Parse(string value)
        {
            ArgumentNullException.ThrowIfNull(value);
            int separator = value.IndexOf(':');
            if (separator < 1)
            {
                throw new FormatException("Expected package:resource.");
            }

            return new ResourceId(value[..separator], value[(separator + 1)..]);
        }

        public override string ToString() => Package + ":" + Name;
    }

    public sealed class ResourceScope
    {
        public IReadOnlyList<string> Packages { get; }

        public ResourceScope(params string[] packages)
        {
            ArgumentNullException.ThrowIfNull(packages);
            if (packages.Length == 0)
            {
                throw new ArgumentException("A scope needs at least one package.");
            }

            foreach (string package in packages)
            {
                _ = new ResourceId(package, "validation");
            }

            if (packages.Distinct(StringComparer.Ordinal).Count() != packages.Length)
            {
                throw new ArgumentException("Duplicate scope package.");
            }

            Packages = Array.AsReadOnly((string[])packages.Clone());
        }
    }
}
