using WindEngine.Graphics.Imaging;
using WindEngine.Textures;
using WindEngine.Textures.Upload;

namespace WindEngine.Resources;

public sealed class ResourcePayload : IDisposable
{
    private Action release;
    public ReadOnlyMemory<byte> Bytes { get; private set; }
    internal AssetTextureInfo Texture { get; init; }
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
    internal Memory<byte> TakeWritableBytes(int length, bool preserveContents = true)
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
    internal PreparedTexture? Prepared { get; set; }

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

    /// <summary>Read the remaining bytes from a caller-owned stream.</summary>
    public static ResourcePayload ReadFrom(Stream input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!input.CanSeek)
        {
            using var copy = new MemoryStream();
            input.CopyTo(copy);
            return new(copy.ToArray());
        }
        var bytes = GC.AllocateUninitializedArray<byte>(checked((int)(input.Length - input.Position)));
        input.ReadExactly(bytes);
        return new(bytes);
    }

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
