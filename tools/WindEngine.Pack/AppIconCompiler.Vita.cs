using System.Buffers.Binary;
using System.IO.Compression;

namespace WindEngine.Build;

internal static partial class AppIconCompiler
{
    // The Vita shell requires a 128x128 indexed PNG. Split at the median
    // of the widest RGBA channel to retain the app's palette and alpha.
    private static void WriteVitaIcon(string path, byte[] rgba)
    {
        var groups = new List<int[]> { Enumerable.Range(0, 128 * 128).ToArray() };
        for (int i = 0; i < groups.Count && groups.Count < 256; i++)
        {
            var group = groups[i];
            int channel = -1, range = 0;
            for (int c = 0; c < 4; c++)
            {
                int span = group.Max(n => rgba[n * 4 + c]) - group.Min(n => rgba[n * 4 + c]);
                if (span > range) (channel, range) = (c, span);
            }
            if (channel < 0) continue;
            Array.Sort(group, (x, y) => rgba[x * 4 + channel].CompareTo(rgba[y * 4 + channel]));
            int mid = group.Length / 2;
            groups.Add(group[..mid]);
            groups.Add(group[mid..]);
            groups.RemoveAt(i--);
        }
        var palette = new byte[groups.Count * 3];
        var alpha = new byte[groups.Count];
        var rows = new byte[129 * 128];
        for (int i = 0; i < groups.Count; i++)
        {
            var group = groups[i];
            byte Mean(int c) => (byte)Math.Round(group.Average(n => (double)rgba[n * 4 + c]));
            for (int c = 0; c < 3; c++) palette[3 * i + c] = Mean(c);
            alpha[i] = Mean(3);
            foreach (int n in group) rows[n + n / 128 + 1] = (byte)i;
        }

        using var file = File.Create(path);
        file.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        void Chunk(ReadOnlySpan<byte> tag, ReadOnlySpan<byte> data)
        {
            Span<byte> word = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
            file.Write(word);
            uint crc = uint.MaxValue;
            foreach (var buffer in new[] { tag.ToArray(), data.ToArray() })
            {
                file.Write(buffer);
                foreach (byte octet in buffer)
                {
                    crc ^= octet;
                    for (int bit = 0; bit < 8; bit++)
                        crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0);
                }
            }
            BinaryPrimitives.WriteUInt32BigEndian(word, ~crc);
            file.Write(word);
        }
        Chunk("IHDR"u8, [0,0,0,128, 0,0,0,128, 8,3,0,0,0]);
        Chunk("PLTE"u8, palette);
        Chunk("tRNS"u8, alpha);
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(rows);
        Chunk("IDAT"u8, compressed.ToArray());
        Chunk("IEND"u8, []);
    }
}
