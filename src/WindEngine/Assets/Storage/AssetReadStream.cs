using Microsoft.Win32.SafeHandles;

namespace WindEngine.Assets.Storage;

/// <summary>A seekable, read-only view that cannot expose adjacent bundle data.</summary>
internal sealed class AssetReadStream : Stream
{
    private Stream source;
#if NETSTANDARD2_1 || WINDENGINE_WP7
    private readonly FileStream file;
#else
    private readonly SafeFileHandle file;
#endif
    private Action release;
    private readonly long start;
    private readonly long size;
    private long position;

    internal AssetReadStream(Stream ownedStream, long start, long size)
    {
        try
        {
            ValidateRange(start, size, ownedStream.Length);
            this.start = start;
            this.size = size;
            if (ownedStream.Position != start) ownedStream.Position = start;
            source = ownedStream;
        }
        catch { ownedStream.Dispose(); throw; }
    }

#if NETSTANDARD2_1 || WINDENGINE_WP7
    internal AssetReadStream(FileStream file, long start, long size, Action release)
#else
    internal AssetReadStream(SafeFileHandle file, long start, long size, Action release)
#endif
    {
        this.file = file;
        this.release = release;
        this.start = start;
        this.size = size;
    }

    internal static void ValidateRange(long offset, long length, long available)
    {
        if (offset < 0 || length < 0 || offset > available || length > available - offset)
            throw new InvalidDataException("Asset range is outside its container.");
    }

    public override bool CanRead => source != null || release != null;
    public override bool CanSeek => CanRead;
    public override bool CanWrite => false;
    public override long Length { get { EnsureOpen(); return size; } }
    public override long Position
    {
        get { EnsureOpen(); return position; }
        set => Seek(value, SeekOrigin.Begin);
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        EnsureOpen();
        long next = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => checked(position + offset),
            SeekOrigin.End => checked(size + offset),
            _ => throw new ArgumentOutOfRangeException(nameof(origin))
        };
        if (next < 0 || next > size) throw new IOException("Seek outside the asset.");
        if (source != null) source.Position = checked(start + next);
        return position = next;
    }

    public override int Read(Span<byte> buffer)
    {
        EnsureOpen();
        int count = (int)Math.Min(buffer.Length, size - position);
        if (count == 0) return 0;
        int n;
        if (source != null) n = source.Read(buffer[..count]);
#if NETSTANDARD2_1 || WINDENGINE_WP7
        else lock (file)
        {
            file.Position = start + position;
            n = file.Read(buffer[..count]);
        }
#else
        else n = RandomAccess.Read(file, buffer[..count], start + position);
#endif
        if (n == 0) throw new EndOfStreamException();
        position += n;
        return n;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public override void Flush() => EnsureOpen();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Interlocked.Exchange(ref source, null)?.Dispose();
            Interlocked.Exchange(ref release, null)?.Invoke();
        }
        base.Dispose(disposing);
    }

    private void EnsureOpen() => BclCompat.ThrowIfDisposed(!CanRead, this);
}
