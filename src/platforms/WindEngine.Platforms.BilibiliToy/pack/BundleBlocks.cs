using System.Buffers.Binary;

// Zstd compresses individual resource records. Large runs can still be identical across records
// (for example geometry shared by two materials). Send one copy inside the same bundle only.
internal static class BundleBlocks
{
    private const int Stride = 4096;

    // Each triplet gives the output offset, an earlier offset in the same output, and a byte count.
    // Offsets are ascending, copies never overlap. Unchanged bundles have no extra header.
    internal static (byte[] Payload, int[] Copies) Compact(byte[] input)
    {
        var markers = new Dictionary<ulong, int>();
        var copies = new List<int>();
        using var literals = new MemoryStream();
        int literalStart = 0;
        for (int index = 0; index <= input.Length - Stride;)
        {
            ulong key = BinaryPrimitives.ReadUInt64LittleEndian(input.AsSpan(index));
            if (index % Stride == 0) markers.TryAdd(key, index);
            if (!markers.TryGetValue(key, out int from) || index - from < Stride ||
                !input.AsSpan(index, Stride).SequenceEqual(input.AsSpan(from, Stride)))
            {
                index++;
                continue;
            }
            int count = Stride, max = Math.Min(index - from, input.Length - index);
            while (count < max && input[index + count] == input[from + count]) count++;
            literals.Write(input.AsSpan(literalStart, index - literalStart));
            copies.Add(index);
            copies.Add(from);
            copies.Add(count);
            index += count;
            literalStart = index;
        }
        if (copies.Count == 0) return (input, []);
        literals.Write(input.AsSpan(literalStart));
        return (literals.ToArray(), copies.ToArray());
    }
}
