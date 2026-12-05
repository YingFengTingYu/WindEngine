using System.Globalization;
using System.IO.Compression;
using WindEngine;

internal static class UnicodeTextTests
{
    public static void Boundaries()
    {
        foreach (string suite in new[] { "GraphemeBreakTest", "LineBreakTest" })
        {
            using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "text", suite + "-16.txt.gz"));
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
                int[] actual = suite == "LineBreakTest" ? UnicodeBreaks.Opportunities(value).Select((ok, i) => ok ? i : -1).Where(i => i >= 0).ToArray()
                    : [.. UnicodeBreaks.Starts(value), value.Length];
                if (!actual.SequenceEqual(expected)) throw new Exception($"{suite}: {line}; got {string.Join(',', actual)}");
                count++;
            }
            if (count < 1000) throw new Exception("Incomplete Unicode boundary data.");
        }
    }

    public static void Bidi()
    {
        using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "text", "BidiCharacterTest-16.txt.gz"));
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
        if (count < 90000) throw new Exception("Incomplete Unicode bidi data.");
    }
}
