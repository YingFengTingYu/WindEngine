namespace WindEngine;

internal enum BidiClass : byte { L, R, AL, EN, ES, ET, AN, CS, NSM, BN, B, S, WS, ON, LRE, LRO, RLE, RLO, PDF, LRI, RLI, FSI, PDI }
internal enum JoiningType : byte { U, R, L, D, C, T }
internal sealed partial class UnicodeTextData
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

    private static readonly Lock loadLock = new();
    private static UnicodeTextData data;
    private static UnicodeTextData Data => Volatile.Read(ref data) ?? Load(null);
    private readonly RangeTable bidi, joining, vertical, emoji, grapheme, indic, pictographic, breaks, eastAsian, categories, ignorable;
    private readonly Dictionary<int, int> mirrors, brackets;

    internal static void Initialize(ResourceRef<BinaryResource> resource) => _ = Volatile.Read(ref data) ?? Load(resource);

    private static UnicodeTextData Load(ResourceRef<BinaryResource> resource)
    {
        lock (loadLock)
        {
            if (data != null) return data;
            var loaded = resource != null
                ? EngineTextResources.Read(resource, static bytes => new UnicodeTextData(bytes))
                : EngineTextResources.ReadStandalone(nameof(EngineResources.Unicode18), static bytes => new UnicodeTextData(bytes));
            Volatile.Write(ref data, loaded);
            return loaded;
        }
    }

    private UnicodeTextData(ReadOnlyMemory<byte> bytes)
    {
        using var reader = new BinaryReader(new ReadOnlyMemoryStream(bytes));
        bidi = new(reader);
        joining = new(reader);
        mirrors = ReadPairs(reader);
        brackets = ReadPairs(reader);
        vertical = new(reader);
        emoji = new(reader);
        grapheme = new(reader);
        indic = new(reader);
        pictographic = new(reader);
        breaks = new(reader);
        eastAsian = new(reader);
        categories = new(reader);
        ignorable = new(reader);
        if (reader.BaseStream.Position < reader.BaseStream.Length) normalization = new(reader);
    }

    private static Dictionary<int, int> ReadPairs(BinaryReader reader)
    {
        int count = reader.ReadInt32();
        var pairs = new Dictionary<int, int>(count);
        for (int i = 0; i < count; i++) pairs.Add(reader.ReadInt32(), reader.ReadInt32());
        return pairs;
    }
    internal static GraphemeClass Grapheme(int c) => (GraphemeClass)Data.grapheme.Get(c);
    internal static int Indic(int c) => Data.indic.Get(c);
    internal static bool Pictographic(int c) => Data.pictographic.Get(c) != 0;
    internal static LineClass LineBreak(int c) => (LineClass)Data.breaks.Get(c);
    internal static bool EastAsian(int c) => Data.eastAsian.Get(c) is 2 or 3 or 5;
    internal static int Category(int c) => Data.categories.Get(c);
    public static BidiClass Direction(int scalar) => (BidiClass)Data.bidi.Get(scalar);
    public static JoiningType Joining(int scalar) => (JoiningType)Data.joining.Get(scalar);
    public static int Mirror(int scalar) => Data.mirrors.GetValueOrDefault(scalar, scalar);
    public static int Bracket(int scalar) => Data.brackets.GetValueOrDefault(scalar);
    internal static bool DefaultIgnorable(int scalar) => Data.ignorable.Get(scalar) != 0;
    internal static bool EmojiPresentation(int scalar) => Data.emoji.Get(scalar) != 0;
    public static int VerticalOrientation(int scalar) => Data.vertical.Get(scalar);
}
