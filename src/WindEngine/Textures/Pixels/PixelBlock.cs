using System.Runtime.InteropServices;

namespace WindEngine.Textures.Pixels;

internal static class PixelBlock
{
    // Clip only on store. Selectors, interpolation and partition indices use the full footprint.
    internal static void Store(ReadOnlySpan<Rgba8> block, int blockWidth, int x, int y,
        int width, int height, Span<byte> output)
    {
        // Most mips consist almost entirely of full 4x4 blocks. Constant-size row copies
        // avoid per-row length calculations and leave only the clipped edges on the slow path.
        if (blockWidth == 4 && block.Length == 16 && width - x >= 4 && height - y >= 4)
        {
            var bytes = MemoryMarshal.AsBytes(block);
            int offset = (y * width + x) * 4, stride = width * 4;
            bytes[..16].CopyTo(output[offset..]);
            bytes[16..32].CopyTo(output[(offset + stride)..]);
            bytes[32..48].CopyTo(output[(offset + 2 * stride)..]);
            bytes[48..64].CopyTo(output[(offset + 3 * stride)..]);
            return;
        }
        int columns = Math.Min(blockWidth, width - x);
        int rows = Math.Min(block.Length / blockWidth, height - y);
        for (int row = 0; row < rows; row++)
            MemoryMarshal.AsBytes(block.Slice(row * blockWidth, columns))
                .CopyTo(output[(((y + row) * width + x) * 4)..]);
    }
}
