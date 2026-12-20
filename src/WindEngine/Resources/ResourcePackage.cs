#nullable enable annotations
using System.Collections.ObjectModel;

namespace WindEngine.Resources
{
    public sealed record ResourceDescriptor
    {
        public ResourceId Id { get; }
        public string Type { get; }
        public int FormatVersion { get; }
        public string Group { get; }
        public string Path { get; }
        public string Bundle { get; }
        public IReadOnlyList<string> Dependencies { get; }
        public IReadOnlyDictionary<string, string> Properties { get; }

        public ResourceDescriptor(ResourceId id, string type, int formatVersion, string group, string path, IReadOnlyDictionary<string, string>? properties = null,
            string? bundle = null, IReadOnlyList<string>? dependencies = null)
        {
            if (string.IsNullOrWhiteSpace(id.Package) || string.IsNullOrWhiteSpace(id.Name))
            {
                throw new ArgumentException("Resource ID is required.");
            }

            BclCompat.ThrowIfNullOrWhiteSpace(type);
            if (formatVersion < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(formatVersion));
            }

            Id = id;
            Type = type;
            FormatVersion = formatVersion;
            Group = group ?? throw new ArgumentNullException(nameof(group));
            Bundle = bundle ?? Group;
            Dependencies = dependencies is { Count: > 0 }
                ? Array.AsReadOnly(dependencies.ToArray()) : Array.Empty<string>();
            Path = path ?? throw new ArgumentNullException(nameof(path));
            Properties = properties == null || properties.Count == 0 ? BclCompat.EmptyStringDictionary :
                new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(properties, StringComparer.Ordinal));
        }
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
