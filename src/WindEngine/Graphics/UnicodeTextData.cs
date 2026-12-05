namespace WindEngine;

internal enum BidiClass : byte { L, R, AL, EN, ES, ET, AN, CS, NSM, BN, B, S, WS, ON, LRE, LRO, RLE, RLO, PDF, LRI, RLI, FSI, PDI }
internal enum JoiningType : byte { U, R, L, D, C, T }
internal static class UnicodeTextData
{
    private sealed class RangeTable(BinaryReader reader)
    {
        private readonly (int Start, byte Value)[] entries = ReadRanges(reader);
        private static (int, byte)[] ReadRanges(BinaryReader reader)
        {
            var entries = new (int, byte)[reader.ReadInt32()];
            for (int i = 0; i < entries.Length; i++) entries[i] = (reader.ReadInt32(), reader.ReadByte());
            return entries;
        }
        public byte Get(int scalar)
        {
            int low = 0, high = entries.Length;
            while (low + 1 < high)
            {
                int mid = (low + high) / 2;
                if (entries[mid].Start <= scalar) low = mid;
                else high = mid;
            }
            return entries[low].Value;
        }
    }

    private static readonly RangeTable bidi, joining, vertical, emoji;
    private static readonly Dictionary<int, int> mirrors, brackets;
    static UnicodeTextData()
    {
        using var stream = typeof(UnicodeTextData).Assembly.GetManifestResourceStream("WindEngine.Unicode16.bin");
        using var reader = new BinaryReader(stream);
        bidi = new(reader);
        joining = new(reader);
        mirrors = ReadPairs(reader);
        brackets = ReadPairs(reader);
        vertical = new(reader);
        emoji = new(reader);
    }

    private static Dictionary<int, int> ReadPairs(BinaryReader reader)
    {
        int count = reader.ReadInt32();
        var pairs = new Dictionary<int, int>(count);
        for (int i = 0; i < count; i++) pairs.Add(reader.ReadInt32(), reader.ReadInt32());
        return pairs;
    }
    public static BidiClass Direction(int scalar) => (BidiClass)bidi.Get(scalar);
    public static JoiningType Joining(int scalar) => (JoiningType)joining.Get(scalar);
    public static int Mirror(int scalar) => mirrors.GetValueOrDefault(scalar, scalar);
    public static int Bracket(int scalar) => brackets.GetValueOrDefault(scalar);
    internal static bool EmojiPresentation(int scalar) => emoji.Get(scalar) != 0;
    public static int VerticalOrientation(int scalar) => vertical.Get(scalar);
}
