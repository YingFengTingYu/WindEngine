using System.Text;
using System.Text.Json;
using WindEngine.Mod;

if (args is not [var directory] || Environment.Version.Major != 11)
{
    throw new ArgumentException("Run on .NET 11 with the replay directory.");
}

string source = typeof(PlayerTag).Assembly.Location;
string entry = Path.GetFileName(source);
int input = 'q';
var results = Enumerable.Range(0, PlayerTag.CaseCount).ToDictionary(mode => mode, PlayerTag.Observe);

File.WriteAllText(Path.Combine(Directory.CreateDirectory(directory).FullName, "clr.json"), JsonSerializer.Serialize(new[]
{
    Fixture("net11-bcl", "dependency-dispatch", new Dictionary<int, int> { [input] = PlayerTag.Normalize(input) }),
    Fixture("net11-ordinal-casing", "collection.readonly", results)
}));
Console.WriteLine($"PASS net11-ordinal-casing: .NET {Environment.Version} produced {results.Count} results covering every UTF-16 code unit and string, span and Rune cases.");

object Fixture(string name, string hook, object results)
{
    string package = Directory.CreateDirectory(Path.Combine(directory, name)).FullName;
    File.Copy(source, Path.Combine(package, entry), overwrite: true);
    return new { Name = name, Entry = entry, Files = new[] { entry }, Hook = hook, Results = results };
}

public static class PlayerTag
{
    private const int BatchSize = 256;
    private const int BatchCount = (char.MaxValue + 1) / BatchSize;
    private const int TextCaseCount = 13;
    private const int RuneCaseCount = 19;
    public const int CaseCount = BatchCount + 2 * (TextCaseCount + RuneCaseCount);

    [ModCallback("dependency-dispatch")]
    public static int Normalize(int initial) => char.ToUpperOrdinal((char)initial);

    [ModCallback("collection.readonly")]
    public static string Observe(int mode)
    {
        if (mode < BatchCount)
        {
            var snapshot = new char[2 * BatchSize];
            for (int i = 0; i < BatchSize; i++)
            {
                char value = (char)(mode * BatchSize + i);
                snapshot[2 * i] = char.ToUpperOrdinal(value);
                snapshot[2 * i + 1] = char.ToLowerOrdinal(value);
            }
            return Hex(snapshot);
        }

        int test = (mode - BatchCount) / 2;
        bool upper = (mode & 1) == 0;
        if (test >= TextCaseCount)
        {
            return ObserveRune(test - TextCaseCount, upper);
        }
        if (test >= 7)
        {
            return ObserveSpan(test, upper);
        }

        string source = test switch
        {
            0 => "",
            1 => new string('A', 3),
            2 => new string('a', 3),
            3 => "漢ß",
            4 => "a\u0130\u0131\u017F\u00B5\u03C2\u03F4\u1E9E\u2126\u212A\u212B",
            5 => "\U00010428\U00010400\U000104D9\U00010597\U00010D50\U00010D71\U0001F680",
            _ => "ASCIi\uD800a\uDFFF\uD800\uD801\uDC28\uD800\uD83D\uDE80\0"
        };
        string result = upper ? source.ToUpperOrdinal() : source.ToLowerOrdinal();
        return (ReferenceEquals(source, result) ? "same/" : "different/") + Hex(result.ToCharArray());
    }

    private static string ObserveRune(int test, bool upper)
    {
        Rune value;
        bool created = true;
        switch (test)
        {
            case 16:
                created = Rune.TryCreate('\uD801', '\uDC28', out value);
                break;
            case 17:
                created = Rune.TryCreate('\uDC28', out value);
                break;
            default:
                try
                {
                    value = test switch
                    {
                        0 => default,
                        1 => new Rune('\u017F'),
                        2 => new Rune('\u00B5'),
                        3 => new Rune('\uD801', '\uDC28'),
                        4 => new Rune('\uD801', '\uDC00'),
                        5 => new Rune(0x104D9u),
                        6 => new Rune(0x10570),
                        7 => new Rune(0x10597),
                        8 => new Rune(0x10CC0),
                        9 => new Rune(0x10C80),
                        10 => new Rune(0x10D72),
                        11 => new Rune(0x10D52),
                        12 => new Rune(0x118C1),
                        13 => new Rune(0x16E4A),
                        14 => new Rune(0x1E922),
                        15 => new Rune(0x1F680),
                        _ => new Rune(0x110000)
                    };
                }
                catch (ArgumentOutOfRangeException)
                {
                    return "invalid scalar";
                }
                break;
        }

        Rune mapped = upper ? Rune.ToUpperOrdinal(value) : Rune.ToLowerOrdinal(value);
        var values = new Rune[2];
        values[1] = mapped;
        object boxed = values[1];
        object secondBox = values[1];
        bool identity = !ReferenceEquals(boxed, secondBox) && boxed.GetType() == typeof(Rune);
        bool equality = mapped.Equals(boxed) && mapped.Equals(values[1]) && (Rune)boxed == mapped &&
            ((mapped != values[0]) == (mapped.Value != 0));
        return (created ? "created/" : "rejected/") + mapped.Value.ToString() + "/" +
            Hex(mapped.ToString().ToCharArray()) + "/" + (identity && equality ? "scalar" : "invalid value semantics");
    }

    private static unsafe string ObserveSpan(int test, bool upper)
    {
        char[] buffer = "!Ab\u017F\uD801\uDC28!".ToCharArray();
        ReadOnlySpan<char> source;
        Span<char> destination;
        int count;
        switch (test)
        {
            case 7:
                source = "\u00B5\uD800\U00010428".AsSpan();
                destination = new Span<char>(buffer, 1, buffer.Length - 1);
                count = CopyCase(source, destination, upper);
                break;
            case 8:
                source = "\uD800Ab".AsSpan();
                destination = new Span<char>(buffer, 1, 2);
                count = CopyCase(source, destination, upper);
                break;
            case 9:
                source = new ReadOnlySpan<char>(buffer, 1, 3);
                destination = new Span<char>(buffer, 2, 1);
                count = CopyCase(source, destination, upper);
                break;
            case 10:
                source = new ReadOnlySpan<char>(buffer, 1, 2);
                destination = new Span<char>(buffer, 3, 4);
                count = CopyCase(source, destination, upper);
                break;
            case 11:
                fixed (char* pointer = buffer)
                {
                    source = new ReadOnlySpan<char>(pointer + 2, 2);
                    destination = new Span<char>(buffer, 1, 2);
                    count = CopyCase(source, destination, upper);
                }
                break;
            default:
                count = CopyCase(ReadOnlySpan<char>.Empty, Span<char>.Empty, upper);
                break;
        }
        return count.ToString() + "/" + Hex(buffer);
    }

    private static int CopyCase(ReadOnlySpan<char> source, Span<char> destination, bool upper)
    {
        try
        {
            return upper ? source.ToUpperOrdinal(destination) : source.ToLowerOrdinal(destination);
        }
        catch (InvalidOperationException)
        {
            return -2;
        }
    }

    private static string Hex(char[] values)
    {
        const string digits = "0123456789ABCDEF";
        var result = new char[4 * values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            int value = values[i];
            result[4 * i] = digits[value >> 12];
            result[4 * i + 1] = digits[(value >> 8) & 15];
            result[4 * i + 2] = digits[(value >> 4) & 15];
            result[4 * i + 3] = digits[value & 15];
        }
        return new string(result);
    }
}
