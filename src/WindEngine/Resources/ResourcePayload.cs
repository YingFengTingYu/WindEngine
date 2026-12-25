#nullable enable annotations
using WindEngine.IO;

namespace WindEngine.Resources;

/// <summary>Bytes or a stream factory valid for the lifetime declared by the loader.</summary>
public sealed class ResourcePayload : IDisposable
{
    private Action release;
    private Action<byte[]> returnBuffer;
    private byte[] storage;
    private int disposed;
    private Func<Stream> openStream;

    public ReadOnlyMemory<byte> Bytes { get; internal set; }

    public ResourcePayload(ReadOnlyMemory<byte> bytes, Action? release = null)
    {
        Bytes = bytes;
        this.release = release;
    }

    /// <summary>The factory must return a new, readable and seekable stream for each caller.</summary>
    public static ResourcePayload FromStreamFactory(Func<Stream> openRead, Action? release = null)
    {
        BclCompat.ThrowIfNull(openRead);
        return new ResourcePayload(ReadOnlyMemory<byte>.Empty, release) { openStream = openRead };
    }

    // Only storage handed over exclusively can be reused for an in-place conversion.
    internal ResourcePayload(byte[] storage, Action<byte[]> returnBuffer, int length)
    {
        Bytes = storage.AsMemory(0, length);
        this.storage = storage;
        this.returnBuffer = returnBuffer;
    }

    internal Span<byte> WritableBytes => storage.AsSpan(0, Bytes.Length);

    internal Memory<byte> WritableStorage => storage;

    // A retained, dedicated array can outlive its lease. Borrowed buffers and
    // native storage must be detached before handing bytes to a background reader.
    internal ReadOnlyMemory<byte> Snapshot() =>
        release == null && returnBuffer == null ? Bytes : Bytes.ToArray();

    /// <summary>Opens an independent cursor. Transient loaders must finish reading before returning.</summary>
    public Stream OpenRead()
    {
        BclCompat.ThrowIfDisposed(Volatile.Read(ref disposed) != 0, this);
        if (openStream == null) return new ReadOnlyMemoryStream(Bytes);
        var cursor = openStream() ?? throw new IOException("The resource stream factory returned null.");
        if (cursor.CanRead && cursor.CanSeek) return cursor;
        cursor.Dispose();
        throw new IOException("Resource streams must be readable and seekable.");
    }

    /// <summary>Read the remaining bytes from a caller-owned stream.</summary>
    public static ResourcePayload ReadFrom(Stream input)
    {
        BclCompat.ThrowIfNull(input);
        if (!input.CanSeek)
        {
            using var copy = new MemoryStream();
            input.CopyTo(copy);
            return new(copy.GetBuffer().AsMemory(0, checked((int)copy.Length)));
        }
        var bytes = BclCompat.AllocateUninitializedArray<byte>(checked((int)(input.Length - input.Position)));
        input.ReadExactly(bytes);
        return new(bytes);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        Bytes = default;
        openStream = null;
        var buffer = storage;
        storage = null;
        returnBuffer?.Invoke(buffer);
        returnBuffer = null;
        Interlocked.Exchange(ref release, null)?.Invoke();
    }
}
