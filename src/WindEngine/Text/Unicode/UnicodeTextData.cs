using WindEngine.IO;
using WindEngine.Resources;

namespace WindEngine.Text.Unicode;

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

    private static readonly SystemLock loadLock = new();
    private static UnicodeTextData data;
    private static UnicodeTextData Data => Volatile.Read(ref data) ?? Load(null);
    private readonly RangeTable bidi, joining, vertical, emoji, grapheme, indic, pictographic, breaks, eastAsian, categories, ignorable;
    private readonly Dictionary<int, int> mirrors, brackets;
    private readonly RangeTable scripts, words;
    private readonly string[] scriptTags;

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
        if (reader.BaseStream.Position < reader.BaseStream.Length)
        {
            scriptTags = new string[reader.ReadInt32()];
            for (int i = 0; i < scriptTags.Length; i++) scriptTags[i] = System.Text.Encoding.ASCII.GetString(reader.ReadBytes(4));
            scripts = new(reader);
        }
        if (reader.BaseStream.Position < reader.BaseStream.Length) words = new(reader);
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
    internal static WordClass WordBreak(int c) => Data.words is { } table ? (WordClass)table.Get(c) : LegacyWordBreak(c);
    internal static bool EastAsian(int c) => Data.eastAsian.Get(c) is 2 or 3 or 5;
    internal static int Category(int c) => Data.categories.Get(c);
    public static BidiClass Direction(int scalar) => (BidiClass)Data.bidi.Get(scalar);
    public static JoiningType Joining(int scalar) => (JoiningType)Data.joining.Get(scalar);
    public static int Mirror(int scalar) => Data.mirrors.GetValueOrDefault(scalar, scalar);
    public static int Bracket(int scalar) => Data.brackets.GetValueOrDefault(scalar);
    internal static bool DefaultIgnorable(int scalar) => Data.ignorable.Get(scalar) != 0;
    internal static bool EmojiPresentation(int scalar) => Data.emoji.Get(scalar) != 0;
    // Catalogs generated before the Unicode script table use the original selection rules.
    private static string LegacyScript(int scalar) => scalar switch
    {
        >= 0x0e00 and <= 0x0e7f => "thai",
        >= 0x0980 and <= 0x09ff => "bng2",
        >= 0x0a00 and <= 0x0a7f => "gur2",
        >= 0x0b00 and <= 0x0b7f => "ory2",
        >= 0x0c80 and <= 0x0cff => "knd2",
        >= 0xa980 and <= 0xa9df => "java",
        >= 0x1000 and <= 0x109f or >= 0xa9e0 and <= 0xa9ff or >= 0xaa60 and <= 0xaa7f => "mym2",
        >= 0x0590 and <= 0x05ff or >= 0xfb1d and <= 0xfb4f => "hebr",
        >= 0x0600 and <= 0x06ff or >= 0x0750 and <= 0x077f or >= 0x0870 and <= 0x08ff or >= 0xfb50 and <= 0xfdff or >= 0xfe70 and <= 0xfeff => "arab",
        >= 0x0900 and <= 0x097f or >= 0xa8e0 and <= 0xa8ff => "dev2",
        >= 0x3040 and <= 0x30ff => "kana",
        >= 0x3400 and <= 0x9fff or >= 0x20000 and <= 0x323af => "hani",
        >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= 0xc0 and <= 0x024f => "latn",
        _ => null
    };

    internal static string OpenTypeScript(int scalar)
    {
        var source = Data;
        if (source.scripts == null) return LegacyScript(scalar);
        byte script = source.scripts.Get(scalar);
        return script == 0 ? null : source.scriptTags[script];
    }
    public static int VerticalOrientation(int scalar) => Data.vertical.Get(scalar);
}
