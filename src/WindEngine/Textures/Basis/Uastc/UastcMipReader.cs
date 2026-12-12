namespace WindEngine.Textures.Basis;

// The largest temporary buffer and the Zstd context are reused across mip levels.
// A caller that can transcode in place may lend its destination for decompression.
internal sealed class UastcMipReader(ReadOnlySpan<byte> container) : IDisposable
{
    private readonly ZstdSharp.Decompressor decoder =
        BasisContainer.Supercompression(container) == 2 ? new() : null;
    private byte[] scratch;

    internal ReadOnlySpan<byte> Read(ReadOnlySpan<byte> bytes, AssetMip mip, Span<byte> workspace = default)
    {
        var input = bytes.Slice(checked((int)mip.Offset), mip.Length);
        int size = TextureLayout.ByteCount("uastc", mip.Width, mip.Height);
        if (decoder == null)
        {
            if (input.Length != size) throw new InvalidDataException("Invalid UASTC block count.");
            return input;
        }
        if (workspace.Length != size)
        {
            if (scratch == null || scratch.Length < size) scratch = GC.AllocateUninitializedArray<byte>(size);
            workspace = scratch.AsSpan(0, size);
        }
        if (decoder.Unwrap(input, workspace) != size) throw new InvalidDataException("Invalid compressed UASTC mip.");
        return workspace;
    }

    public void Dispose() => decoder?.Dispose();
}
