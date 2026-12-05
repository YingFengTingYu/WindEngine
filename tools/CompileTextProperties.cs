// dotnet run --file tools/CompileTextProperties.cs -- <Unicode 16 UCD directory> <output>
using System.Globalization;
using System.Text;

if (args.Length != 2) throw new ArgumentException("Expected a UCD directory and a destination file.");
using var output = new BinaryWriter(File.Create(args[1]), Encoding.UTF8);
WriteRanges("DerivedBidiClass", "L R AL EN ES ET AN CS NSM BN B S WS ON LRE LRO RLE RLO PDF LRI RLI FSI PDI");
WriteRanges("DerivedJoiningType", "U R L D C T");
WritePairs("BidiMirroring", false);
WritePairs("BidiBrackets", true);
WriteRanges("VerticalOrientation", "R U Tr Tu");
WriteRanges("emoji-data", "No Emoji_Presentation", "Emoji_Presentation");

List<string[]> Records(string name, bool defaults)
{
    var result = new List<string[]>();
    foreach (var input in File.ReadLines(Path.Combine(args[0], name + ".txt")))
    {
        var line = input.Trim();
        if (defaults != line.StartsWith("# @missing:")) continue;
        if (defaults) line = line[11..];
        line = line.Split('#')[0].Trim();
        if (line.Length > 0) result.Add(line.Split(';', StringSplitOptions.TrimEntries));
    }
    return result;
}
int Hex(string value) => int.Parse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

void WriteRanges(string name, string values, string propertyFilter = null)
{
    var names = values.Split(' ');
    var table = new byte[0x110000];
    foreach (var row in Records(name, true).Concat(Records(name, false)))
    {
        if (propertyFilter != null && row[1] != propertyFilter) continue;
        string property = row[1] switch {
            "Left_To_Right" => "L", "Right_To_Left" => "R", "Arabic_Letter" => "AL", "European_Terminator" => "ET",
            "Non_Joining" => "U", "Rotated" => "R", _ => row[1]
        };
        int code = Array.IndexOf(names, property);
        if (code < 0) throw new InvalidDataException(property);
        var bounds = row[0].Split("..");
        Array.Fill(table, (byte)code, Hex(bounds[0]), Hex(bounds[^1]) - Hex(bounds[0]) + 1);
    }
    var ranges = new List<int> { 0 };
    for (int i = 1; i < table.Length; i++) if (table[i] != table[i - 1]) ranges.Add(i);
    output.Write(ranges.Count);
    foreach (int start in ranges) { output.Write(start); output.Write(table[start]); }
}
void WritePairs(string name, bool brackets)
{
    var rows = Records(name, false);
    output.Write(rows.Count);
    foreach (var row in rows)
    {
        output.Write(Hex(row[0]));
        int pair = Hex(row[1]);
        output.Write(brackets && row[2] == "c" ? -pair : pair);
    }
}
