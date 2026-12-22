#nullable enable annotations
using System.Collections.ObjectModel;

namespace WindEngine.Resources
{
    /// <summary>One concrete source. All sources of a descriptor share its ID, group and loader.</summary>
    public sealed record ResourceSource
    {
        public ResourceVariant Variant { get; }
        public string Path { get; }
        public string Bundle { get; }
        public IReadOnlyList<string> Dependencies { get; }
        public IReadOnlyDictionary<string, string> Properties { get; }

        public ResourceSource(ResourceVariant variant, string path, string bundle,
            IReadOnlyDictionary<string, string>? properties = null, IReadOnlyList<string>? dependencies = null)
        {
            Variant = variant.Normalize();
            Path = path ?? throw new ArgumentNullException(nameof(path));
            Bundle = bundle ?? throw new ArgumentNullException(nameof(bundle));
            Dependencies = dependencies is { Count: > 0 }
                ? Array.AsReadOnly(dependencies.ToArray()) : Array.Empty<string>();
            Properties = properties == null || properties.Count == 0 ? BclCompat.EmptyStringDictionary :
                new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(properties, StringComparer.Ordinal));
        }
    }

    public sealed record ResourceDescriptor
    {
        public ResourceId Id { get; }
        public string Type { get; }
        public int FormatVersion { get; }
        public string Group { get; }
        public IReadOnlyList<ResourceSource> Variants { get; }
        public ResourceSource? Selected { get; private init; }
        private ResourceSource Source => Selected ?? throw new KeyNotFoundException($"No matching source for {Id}.");
        public string Path => Source.Path;
        public string Bundle => Source.Bundle;
        public IReadOnlyList<string> Dependencies => Selected?.Dependencies ?? Array.Empty<string>();
        public IReadOnlyDictionary<string, string> Properties => Selected?.Properties ?? BclCompat.EmptyStringDictionary;

        public ResourceDescriptor(ResourceId id, string type, int formatVersion, string group, string path,
            IReadOnlyDictionary<string, string>? properties = null, string? bundle = null, IReadOnlyList<string>? dependencies = null)
            : this(id, type, formatVersion, group, [new ResourceSource(ResourceVariant.Default, path, bundle ?? group, properties, dependencies)]) { }

        public ResourceDescriptor(ResourceId id, string type, int formatVersion, string group, IReadOnlyList<ResourceSource> variants)
        {
            if (string.IsNullOrWhiteSpace(id.Package) || string.IsNullOrWhiteSpace(id.Name))
                throw new ArgumentException("Resource ID is required.");
            BclCompat.ThrowIfNullOrWhiteSpace(type);
            if (formatVersion < 1) throw new ArgumentOutOfRangeException(nameof(formatVersion));
            Id = id;
            Type = type;
            FormatVersion = formatVersion;
            Group = group ?? throw new ArgumentNullException(nameof(group));
            Variants = Array.AsReadOnly(variants.ToArray());
            if (Variants.Count != 1) ResourceVariant.Validate(Variants.Select(v => v.Variant));
            Selected = Variants.FirstOrDefault(v => v.Variant == ResourceVariant.Default);
        }

        internal bool Variable => Variants.Count != 1 || Variants[0].Variant != ResourceVariant.Default;
        internal ResourceDescriptor Select(ResourceSelection selection) =>
            Variable ? WithSource(selection.Choose(Variants, v => v.Variant)) : this;
        internal ResourceDescriptor WithSource(ResourceSource? source) =>
            ReferenceEquals(Selected, source) ? this : this with { Selected = source };
    }

    public interface IResourcePackage : IDisposable
    {
        string Name { get; }

        IReadOnlyList<ResourceDescriptor> Descriptors { get; }

        ResourcePayload Acquire(ResourceDescriptor descriptor, ResourcePayloadUsage usage = ResourcePayloadUsage.Retained);
        IEnumerable<ResourceDescriptor> Group(string name) => Descriptors.Where(item => item.Group == name);
    }

    /// <summary>Describes how long the loader needs the input bytes.</summary>
    public enum ResourcePayloadUsage
    {
        /// <summary>The resource may reference its payload until the last lease is released.</summary>
        Retained,
        /// <summary>Load reads the data synchronously without retaining any byte views or streams.</summary>
        Transient,
        /// <summary>Open independent, seekable streams on demand. Packages may provide resident bytes instead.</summary>
        Streamed
    }

    public interface IResourceLoader<T>
        where T : class
    {
        string Type { get; }

        int FormatVersion { get; }

        ResourcePayloadUsage PayloadUsage => ResourcePayloadUsage.Retained;

        /// <summary>Opt in only for leaf assets that never resolve dependencies or retain their load context.</summary>
        bool CanShareAcrossViews => false;

        T Load(ResourceLoadContext context, ResourcePayload payload);
        void Unload(T asset)
        {
            if (asset is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }
}
