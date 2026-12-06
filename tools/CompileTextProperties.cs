// Input: https://www.unicode.org/Public/18.0.0/ucd/UCD.zip
// dotnet run --file tools/CompileTextProperties.cs -- UCD.zip assets/text/Unicode18.bin tests/WindEngine.Tests/Fixtures/text
using System.IO.Compression;
using System.Globalization;
using System.Text;

if (args.Length != 3) throw new ArgumentException("Expected the Unicode 18.0.0 UCD.zip, destination file and test fixture directory.");
using var zip = ZipFile.OpenRead(args[0]);
using var version = new StreamReader(zip.GetEntry("ReadMe.txt").Open());
if (!version.ReadToEnd().Contains("final data files for version 18.0.0")) throw new InvalidDataException("Expected UCD 18.0.0.");
using var output = new BinaryWriter(File.Create(args[1]), Encoding.UTF8);
WriteRanges("extracted/DerivedBidiClass", "L R AL EN ES ET AN CS NSM BN B S WS ON LRE LRO RLE RLO PDF LRI RLI FSI PDI");
WriteRanges("extracted/DerivedJoiningType", "U R L D C T");
WritePairs("BidiMirroring", false);
WritePairs("BidiBrackets", true);
WriteRanges("VerticalOrientation", "R U Tr Tu");
WriteRanges("emoji/emoji-data", "No Emoji_Presentation", "Emoji_Presentation");
WriteRanges("auxiliary/GraphemeBreakProperty", "Other CR LF Control Extend ZWJ Regional_Indicator Prepend SpacingMark L V T LV LVT");
WriteRanges("DerivedCoreProperties", "None Consonant Extend Linker", "InCB");
WriteRanges("emoji/emoji-data", "No Extended_Pictographic", "Extended_Pictographic");
WriteRanges("LineBreak", "XX AI AK AL AP AS B2 BA BB BK CB CJ CL CM CP CR EB EM EX GL H2 H3 HH HL HY ID IN IS JL JT JV LF NL NS NU OP PO PR QU RI SA SG SP SY VF VI WJ ZW ZWJ");
WriteRanges("EastAsianWidth", "N A F H Na W");
WriteRanges("extracted/DerivedGeneralCategory", "Cn Mc Mn Pi Pf Other");
WriteRanges("DerivedCoreProperties", "No Default_Ignorable_Code_Point", "Default_Ignorable_Code_Point");
WriteRanges("extracted/DerivedCombiningClass", string.Join(' ', Enumerable.Range(0, 256)));
WriteRanges("DerivedNormalizationProps", "Yes N M", "NFC_QC");
var exclusions = new HashSet<int>();
foreach (var row in Records("DerivedNormalizationProps", false).Where(r => r[1] == "Full_Composition_Exclusion"))
{
    var bounds = row[0].Split("..");
    for (int c = Hex(bounds[0]); c <= Hex(bounds[^1]); c++) exclusions.Add(c);
}
var mappings = Records("UnicodeData", false).Where(r => r[5].Length > 0 && r[5][0] != '<').ToList();
output.Write(mappings.Count);
foreach (var row in mappings)
{
    int c = Hex(row[0]);
    var sequence = row[5].Split(' ');
    output.Write(c);
    output.Write((byte)sequence.Length);
    foreach (string part in sequence) output.Write(Hex(part));
    output.Write(sequence.Length == 2 && !exclusions.Contains(c));
}
WriteScripts();
WriteRanges("auxiliary/WordBreakProperty", "Other CR LF Newline Extend Format ZWJ WSegSpace ALetter Hebrew_Letter Numeric Katakana ExtendNumLet MidLetter MidNum MidNumLet Single_Quote Double_Quote Regional_Indicator");

foreach (string path in new[] { "auxiliary/GraphemeBreakTest", "auxiliary/LineBreakTest", "auxiliary/WordBreakTest", "BidiCharacterTest", "BidiTest", "NormalizationTest", "extracted/DerivedGeneralCategory" })
{
    using var input = zip.GetEntry(path + ".txt").Open();
    using var file = File.Create(Path.Combine(args[2], Path.GetFileName(path) + "-18.txt.gz"));
    using var gzip = new GZipStream(file, CompressionLevel.SmallestSize);
    input.CopyTo(gzip);
}

List<string[]> Records(string name, bool defaults)
{
    var result = new List<string[]>();
    using var reader = new StreamReader(zip.GetEntry(name + ".txt").Open());
    while (reader.ReadLine() is { } input)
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
            "Non_Joining" => "U", "Rotated" => "R", "Not_Reordered" => "0", _ => row[1]
        };
        if (propertyFilter is "InCB" or "NFC_QC") property = row[2];
        if (name == "extracted/DerivedGeneralCategory" && !names.Contains(property)) property = "Other";
        int code = Array.IndexOf(names, property);
        if (code < 0) throw new InvalidDataException(property);
        var bounds = row[0].Split("..");
        Array.Fill(table, (byte)code, Hex(bounds[0]), Hex(bounds[^1]) - Hex(bounds[0]) + 1);
    }
    WriteTable(table);
}

void WriteScripts()
{
    var aliases = Records("PropertyValueAliases", false).Where(row => row[0] == "sc").ToDictionary(row => row[2], row => row[1]);
    string Tag(string alias) => alias switch
    {
        "Zzzz" or "Zyyy" or "Zinh" => "DFLT",
        "Hira" or "Hrkt" => "kana", "Laoo" => "lao ", "Nkoo" => "nko ", "Vaii" => "vai ", "Yiii" => "yi  ",
        "Deva" => "dev2", "Beng" => "bng2", "Mymr" => "mym2", "Gujr" => "gjr2", "Guru" => "gur2",
        "Knda" => "knd2", "Mlym" => "mlm2", "Orya" => "ory2", "Taml" => "tml2", "Telu" => "tel2",
        _ => alias.ToLowerInvariant()
    };
    string[] tags = ["DFLT", .. aliases.Values.Select(Tag).Where(t => t != "DFLT").Distinct().Order(StringComparer.Ordinal)];
    var indices = tags.Select((tag, i) => (tag, value: checked((byte)i))).ToDictionary(pair => pair.tag, pair => pair.value);
    var table = new byte[0x110000];
    void Fill(string range, string tag)
    {
        var bounds = range.Split("..");
        Array.Fill(table, indices[tag], Hex(bounds[0]), Hex(bounds[^1]) - Hex(bounds[0]) + 1);
    }
    foreach (var row in Records("Scripts", false)) Fill(row[0], Tag(aliases[row[1]]));
    foreach (var row in Records("ScriptExtensions", false))
    {
        var scripts = row[1].Split(' ').Select(Tag).Distinct().ToArray();
        if (scripts.Length == 1) Fill(row[0], scripts[0]);
    }
    output.Write(tags.Length);
    foreach (string tag in tags) output.Write(Encoding.ASCII.GetBytes(tag));
    WriteTable(table);
}

void WriteTable(byte[] table)
{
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
