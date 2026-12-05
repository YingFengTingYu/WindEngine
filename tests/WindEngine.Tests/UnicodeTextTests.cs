using System.Globalization;
using System.IO.Compression;
using WindEngine;

internal static class UnicodeTextTests
{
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
