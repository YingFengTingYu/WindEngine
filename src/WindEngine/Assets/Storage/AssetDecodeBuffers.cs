using System.Diagnostics;
using WindEngine.Assets.Catalog;
using WindEngine.Resources;
using WindEngine.IO;

namespace WindEngine.Assets.Storage;

// Each package reuses its Zstd decoder. Reads own independent buffers, so a slow
// stream never holds the decoder lock or blocks another read on the same package.
internal sealed class AssetDecodeBuffers : IDisposable
{
    // A maximum-sized output can coexist with compressed input across successive reads.
    private static readonly BufferPool outputs = new(32 << 20, 4);
    private static readonly BufferPool inputs = new(8 << 20, 2);

    internal static long IdleBytes => outputs.IdleBytes + inputs.IdleBytes;
    internal static long TrimIdle(long cutoff) => outputs.Trim(cutoff) + inputs.Trim(cutoff);

    // Use one monotonic clock across applications and threads. A second app's
    // faster frame rate must not age buffers that the first one just returned.
    internal static long TrimExpired(long now) => TrimIdle(now - 60L * Stopwatch.Frequency);

    private sealed class BufferPool(int budget, int slots)
    {
        private readonly SystemLock gate = new();
        private readonly byte[][] idle = new byte[slots][];
        private readonly long[] returnedAt = new long[slots];
        private int bytes;
        internal int IdleBytes { get { lock (gate) return bytes; } }

        internal int Trim(long cutoff)
        {
            lock (gate)
            {
                int before = bytes;
                for (int i = 0; i < idle.Length; i++)
                {
                    if (idle[i] == null || returnedAt[i] > cutoff) continue;
                    bytes -= idle[i].Length;
                    idle[i] = null;
                }
                return before - bytes;
            }
        }

        internal byte[] Rent(int size)
        {
            lock (gate)
            {
                int best = -1;
                for (int i = 0; i < idle.Length; i++)
                    if (idle[i] is {} buffer && buffer.Length >= size && (best < 0 || buffer.Length < idle[best].Length)) best = i;
                if (best >= 0)
                {
                    var buffer = idle[best];
                    idle[best] = null;
                    bytes -= buffer.Length;
                    return buffer;
                }
            }
            return BclCompat.AllocateUninitializedArray<byte>(size);
        }

        internal void Return(byte[] buffer)
        {
            if (buffer.Length == 0 || buffer.Length > budget) return;
            lock (gate)
            {
                // Keep smaller useful slots when larger resident buffers already prevent admission.
                int occupied = 0;
                foreach (var retained in idle)
                    if (retained != null && retained.Length >= buffer.Length) occupied += retained.Length;
                if (buffer.Length > budget - occupied) return;
                for (;;)
                {
                    int empty = -1, smallest = -1;
                    for (int i = 0; i < idle.Length; i++)
                    {
                        if (idle[i] == null) empty = i;
                        else if (smallest < 0 || idle[i].Length < idle[smallest].Length) smallest = i;
                    }
                    if (empty >= 0 && buffer.Length <= budget - bytes)
                    {
                        idle[empty] = buffer;
                        returnedAt[empty] = Stopwatch.GetTimestamp();
                        bytes += buffer.Length;
                        return;
                    }
                    if (smallest < 0 || idle[smallest].Length >= buffer.Length) return;
                    bytes -= idle[smallest].Length;
                    idle[smallest] = null;
                }
            }
        }
    }

    private AssetZstdDecoder decoder;
    private readonly SystemLock gate = new();
    private bool closed;

    internal static ResourcePayload Allocate(int length, int capacity, bool borrow)
    {
        var output = borrow ? outputs.Rent(capacity) : BclCompat.AllocateUninitializedArray<byte>(capacity);
        return new ResourcePayload(output, borrow ? outputs.Return : null, length);
    }

    internal ResourcePayload Read(Stream stream, AssetBlob blob, bool borrow, int capacity = 0)
    {
        BclCompat.ThrowIfDisposed(Volatile.Read(ref closed), this);
        var payload = Allocate(blob.Length, Math.Max(blob.Length, capacity), borrow);
        try
        {
            ReadInto(stream, blob, payload.WritableBytes);
            return payload;
        }
        catch { payload.Dispose(); throw; }
    }

    internal ResourcePayload ReadResident(Stream stream, AssetBlob blob)
    {
        BclCompat.ThrowIfDisposed(Volatile.Read(ref closed), this);
        var owner = new NativeResidentBuffer(blob.Length);
        try
        {
            // Decode into the storage borrowed by the font face, not a second full-sized array.
            ReadInto(stream, blob, owner.GetSpan());
            return new ResourcePayload(owner.Memory, ((IDisposable)owner).Dispose);
        }
        catch { ((IDisposable)owner).Dispose(); throw; }
    }

    private void ReadInto(Stream stream, AssetBlob blob, Span<byte> data)
    {
        if (!blob.Zstd)
        {
            stream.ReadExactly(data);
            return;
        }

        var input = inputs.Rent(blob.StoredLength);
        try
        {
            var stored = input.AsSpan(0, blob.StoredLength);
            stream.ReadExactly(stored);
            lock (gate)
            {
                BclCompat.ThrowIfDisposed(closed, this);
                decoder ??= new AssetZstdDecoder();
                if (decoder.Unwrap(stored, data) != blob.Length)
                    throw new InvalidDataException("Unexpected decoded asset length.");
            }
        }
        finally { inputs.Return(input); }
    }

    public void Dispose()
    {
        lock (gate)
        {
            closed = true;
            decoder?.Dispose(); decoder = null;
        }
    }
}
