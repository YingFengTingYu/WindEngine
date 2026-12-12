using System.Globalization;
using System.IO.Compression;
using WindEngine;
using WindEngine.Text.Bidi;
using WindEngine.Text.Unicode;

internal static class UnicodeTextTests
{
    public static void Boundaries()
    {
        foreach (var (suite, total) in new[] { ("GraphemeBreakTest", 853), ("LineBreakTest", 19346), ("WordBreakTest", 1944) })
        {
            using var file = FontFixture.Open(suite + "-18.txt.gz");
            using var gzip = new GZipStream(file, CompressionMode.Decompress);
            using var reader = new StreamReader(gzip);
            int count = 0;
            while (reader.ReadLine() is { } line)
            {
                string data = line.Split('#')[0].Trim();
                if (data.Length == 0) continue;
                var buffer = new System.Text.StringBuilder();
                var expected = new List<int>();
                foreach (string token in data.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (token == "÷") expected.Add(buffer.Length);
                    else if (token != "×") buffer.Append(char.ConvertFromUtf32(int.Parse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture)));
                }
                string value = buffer.ToString();
                int[] actual = suite switch
                {
                    "LineBreakTest" => Offsets(UnicodeBreaks.Opportunities(value)),
                    "WordBreakTest" => Offsets(UnicodeBreaks.WordBoundaries(value)),
                    _ => [.. UnicodeBreaks.Starts(value), value.Length]
                };
                if (!actual.SequenceEqual(expected)) throw new Exception($"{suite}: {line}; got {string.Join(',', actual)}");
                count++;
            }
            if (count != total) throw new Exception($"Incomplete {suite} data.");
        }

        static int[] Offsets(bool[] boundaries) => Enumerable.Range(0, boundaries.Length).Where(i => boundaries[i]).ToArray();
    }

    public static void Bidi()
    {
        using var file = FontFixture.Open("BidiCharacterTest-18.txt.gz");
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        int count = 0;
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var fields = line.Split(';');
            int[] scalars = fields[0].Split(' ').Select(s => int.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToArray();
            int direction = int.Parse(fields[1], CultureInfo.InvariantCulture);
            var result = BidiParagraph.Resolve(scalars, direction);
            string levels = string.Join(' ', result.Levels.Select(l => l < 0 ? "x" : l.ToString(CultureInfo.InvariantCulture)));
            if (result.BaseLevel.ToString() != fields[2] || levels != fields[3] || string.Join(' ', result.VisualOrder) != fields[4].Trim())
                throw new Exception($"UAX #9 mismatch for {line}: {levels}; {string.Join(' ', result.VisualOrder)}");
            count++;
        }
        if (count != 91707) throw new Exception("Incomplete Unicode bidi data.");
    }

    public static void BidiClasses()
    {
        // One representative per bidi class, with an unpaired neutral for ON.
        const string samples = "Aאا1+$١,\u0300\u00ad\u2029\t !\u202a\u202d\u202b\u202e\u202c\u2066\u2067\u2068\u2069";
        var representatives = samples.ToDictionary(c => UnicodeTextData.Direction(c).ToString(), c => (int)c);
        using var file = FontFixture.Open("BidiTest-18.txt.gz");
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        int[] levels = [], order = [];
        int count = 0;
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            if (line.StartsWith("@Levels:")) { levels = Indices(line[8..]); continue; }
            if (line.StartsWith("@Reorder:")) { order = Indices(line[9..]); continue; }
            if (line[0] == '@') continue;
            var fields = line.Split(';');
            int[] scalars = fields[0].Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Select(name => representatives[name]).ToArray();
            int mask = int.Parse(fields[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            for (int direction = -1; direction <= 1; direction++)
            {
                if ((mask & (1 << (direction + 1))) == 0) continue;
                var result = BidiParagraph.Resolve(scalars, direction);
                if (!result.Levels.SequenceEqual(levels) || !result.VisualOrder.SequenceEqual(order))
                    throw new Exception($"BidiTest {line} direction {direction}, expected [{string.Join(',', levels)}] [{string.Join(',', order)}], got [{string.Join(',', result.Levels)}] [{string.Join(',', result.VisualOrder)}].");
                count++;
            }
        }
        if (count != 770241) throw new Exception("Incomplete Unicode bidi class corpus.");
        static int[] Indices(string field) => field.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s == "x" ? -1 : int.Parse(s, CultureInfo.InvariantCulture)).ToArray();
    }

    public static void CanonicalEquivalence()
    {
        using var file = FontFixture.Open("NormalizationTest-18.txt.gz");
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        int count = 0;
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] is '#' or '@') continue;
            string[] forms = line.Split(';').Take(5).Select(column => string.Concat(column.Trim().Split(' ')
                .Select(s => char.ConvertFromUtf32(int.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture))))).ToArray();
            for (int i = 0; i < forms.Length; i++)
            {
                if (UnicodeTextData.Canonical(forms[i]) != forms[i < 3 ? 1 : 3] ||
                    UnicodeTextData.Canonical(forms[i], compose: false) != forms[i < 3 ? 2 : 4])
                    throw new Exception($"NFC/NFD mismatch for column {i + 1} of {line}");
            }
            count++;
        }
        if (count != 20171) throw new Exception("Incomplete Unicode normalization corpus.");
    }
}
