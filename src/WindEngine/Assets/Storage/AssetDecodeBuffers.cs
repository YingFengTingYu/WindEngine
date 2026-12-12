using ZstdSharp;
using WindEngine.Resources;
using WindEngine.Textures;

namespace WindEngine.Assets;

// One lane has a single decoder and compressed-input buffer. Its decoded buffer is
// exclusively owned by the payload until upload, cancellation or a failed load.
internal sealed class AssetDecodeBuffers : IDisposable
{
    // A maximum-sized output can coexist with compressed input across successive reads.
    private static readonly BufferPool outputs = new(32 << 20, 4);
    private static readonly BufferPool inputs = new(8 << 20, 2);

    private sealed class BufferPool(int budget, int slots)
    {
        private readonly Lock gate = new();
        private readonly byte[][] idle = new byte[slots][];
        private int bytes;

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
            return GC.AllocateUninitializedArray<byte>(size);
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

    private Decompressor decoder;
    private readonly Lock gate = new();
    private bool closed;

    internal ResourcePayload Allocate(AssetTextureInfo texture, string hash, int length, int capacity, bool borrow)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            byte[] output = borrow ? outputs.Rent(capacity) : GC.AllocateUninitializedArray<byte>(capacity);
            return new ResourcePayload(output.AsMemory(0, capacity), borrow ? this : null, length) { Texture = texture, BlobHash = hash };
        }
    }

    internal ResourcePayload Read(Stream stream, AssetBlob blob, AssetTextureInfo texture, bool borrow, int capacity = 0)
    {
        lock (gate)
        {
            var payload = Allocate(texture, blob.Hash, blob.Length, Math.Max(blob.Length, capacity), borrow);
            try
            {
                var data = payload.WritableBytes;
                if (!blob.Zstd) stream.ReadExactly(data);
                else
                {
                    var input = inputs.Rent(blob.StoredLength);
                    try
                    {
                        var stored = input.AsSpan(0, blob.StoredLength);
                        stream.ReadExactly(stored);
                        decoder ??= new Decompressor();
                        if (decoder.Unwrap(stored, data) != blob.Length) throw new InvalidDataException("Unexpected decoded asset length.");
                    }
                    finally { inputs.Return(input); }
                }
                return payload;
            }
            catch { payload.Dispose(); throw; }
        }
    }

    internal void Return(byte[] buffer) => outputs.Return(buffer);

    public void Dispose()
    {
        lock (gate)
        {
            closed = true;
            decoder?.Dispose(); decoder = null;
        }
    }
}
