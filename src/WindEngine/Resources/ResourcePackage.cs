using System.Collections.ObjectModel;

namespace WindEngine
{
    public sealed record ResourceDescriptor
    {
        public ResourceId Id { get; }
        public string Type { get; }
        public int FormatVersion { get; }
        public string Group { get; }
        public string Path { get; }
        public IReadOnlyDictionary<string, string> Properties { get; }

        public ResourceDescriptor(ResourceId id, string type, int formatVersion, string group, string path, IReadOnlyDictionary<string, string> properties = null)
        {
            if (string.IsNullOrWhiteSpace(id.Package) || string.IsNullOrWhiteSpace(id.Name))
            {
                throw new ArgumentException("Resource ID is required.");
            }

            ArgumentException.ThrowIfNullOrWhiteSpace(type);
            if (formatVersion < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(formatVersion));
            }

            Id = id;
            Type = type;
            FormatVersion = formatVersion;
            Group = group ?? throw new ArgumentNullException(nameof(group));
            Path = path ?? throw new ArgumentNullException(nameof(path));
            Properties = properties == null || properties.Count == 0 ? ReadOnlyDictionary<string, string>.Empty :
                new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(properties, StringComparer.Ordinal));
        }
    }

    public interface IResourcePackage : IDisposable
    {
        string Name { get; }

        IReadOnlyList<ResourceDescriptor> Descriptors { get; }

        ResourcePayload Acquire(ResourceDescriptor descriptor);
    }

    public sealed class ResourcePayload : IDisposable
    {
        private Action release;
        public ReadOnlyMemory<byte> Bytes { get; private set; }
        internal Assets.AssetTextureInfo Texture { get; init; }
        internal string BlobHash { get; init; }
        internal Func<Stream> OpenStream { get; init; }
        /// <summary>Opens an independent read-only cursor for a resident or range-backed payload.</summary>
        public Stream OpenRead() => OpenStream?.Invoke() ?? new ReadOnlyMemoryStream(Bytes);
        private readonly Assets.AssetDecodeBuffers bufferOwner;
        private byte[] leasedArray;
        private Memory<byte> writable;

        internal ResourcePayload(Memory<byte> storage, Assets.AssetDecodeBuffers owner, int length)
            : this((ReadOnlyMemory<byte>)storage[..length])
        {
            writable = storage;
            bufferOwner = owner;
            if (owner != null && System.Runtime.InteropServices.MemoryMarshal.TryGetArray(Bytes, out var segment))
                leasedArray = segment.Array;
        }

        internal Span<byte> WritableBytes => writable.Span[..Bytes.Length];

        // Bundle and .tex readers grant exclusive access. External read-only payloads never do.
        internal Memory<byte> TakeUploadBytes(int length, bool preserveContents = true)
        {
            if (writable.Length >= length)
            {
                var result = writable[..length];
                writable = default;
                Bytes = default;
                return result;
            }
            var copy = GC.AllocateUninitializedArray<byte>(length);
            if (preserveContents) Bytes.Span.CopyTo(copy);
            return copy;
        }
        internal Assets.PreparedTexture? Prepared { get; set; }

        internal void ReleaseBytes()
        {
            if (leasedArray != null)
            {
                bufferOwner.Return(leasedArray);
                leasedArray = null;
            }
            Bytes = default;
            writable = default;
            Prepared = null;
        }
        public Image Image { get; }

        public ResourcePayload(ReadOnlyMemory<byte> bytes, Action release = null, Image image = null)
        {
            Bytes = bytes;
            Image = image;
            this.release = release;
        }

        public void Dispose()
        {
            if (leasedArray != null) ReleaseBytes();
            Interlocked.Exchange(ref this.release, null)?.Invoke();
        }
    }

    public interface IResourceLoader<T>
        where T : class
    {
        string Type { get; }

        int FormatVersion { get; }

        /// <summary>True when Load consumes the input synchronously and neither the asset nor the loader
        /// keeps a view or stream over the payload bytes. Bundle storage may then recycle the decoded buffer.</summary>
        bool UsesTransientPayload => false;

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
