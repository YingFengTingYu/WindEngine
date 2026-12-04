using System.Globalization;
using System.Text;
using ICSharpCode.SharpZipLib.Zip;
using WindEngine.Mod;

public static class Awards
{
    private const string RuleFile = "pickup-rules.zip";
    private const string RuleEntry = "规则/pickup.txt";
    private const string Prefix = "coins-v1\npickup-bonus=";
    private const int MaxRuleBytes = 64;
    private static int pickupBonus;

    [ModEntry]
    public static void Load()
    {
        try
        {
            pickupBonus = ReadBonus(RuleFile);
        }
        catch (ZipException)
        {
            throw new FormatException("The pickup rule archive failed ZIP validation.");
        }
    }

    [ModImport("bonus")]
    private static int GameBonus() => throw new NotSupportedException();

    [ModCallback("score.award.v1")]
    public static int Award(int points) => Apply(Convert.ToInt32(ModApi.Proceed()), GameBonus(), pickupBonus);

    private static int Apply(int score, int gameBonus, int ruleBonus) => checked(score + gameBonus + ruleBonus);

    public static void Main() => Observe();

    public static void Observe()
    {
        int initial = ReadBonus(RuleFile);
        int update = ReadBonus("update.zip");
        Console.WriteLine($"loaded {initial}, {update}");
        Console.WriteLine($"scored {Apply(28, 3, initial)}, {Apply(28, 3, update)}, {Apply(30, 3, update)}, {Apply(15, 3, update)}");

        try
        {
            _ = ReadBonus("bad-crc.zip");
            throw new InvalidOperationException("Accepted a bad ZIP CRC.");
        }
        catch (ZipException error) when (error.Message == "CRC mismatch")
        {
            Console.WriteLine("rejected bad CRC");
        }

        CheckInvalidRule("bad-rule.zip", "invalid rule", "Expected a coins-v1 pickup bonus between 0 and 15.");
        CheckInvalidRule("oversized.zip", "oversized rule", "The decompressed pickup rule exceeds 64 bytes.");
        CheckInvalidRule("missing.zip", "missing entry", "The archive has no pickup rule.");

        try
        {
            _ = ReadBonus("absent.zip");
            throw new InvalidOperationException("Accepted a missing archive.");
        }
        catch (FileNotFoundException)
        {
            Console.WriteLine("rejected missing archive");
        }

        foreach (int codepage in new[] { 0, 1200, 1201, 12000, 12001, 20127, 28591, 65001 })
        {
            var bytes = Encoding.GetEncoding(codepage).GetBytes("é");
            Console.WriteLine($"encoding {codepage} {Convert.ToHexString(bytes)}");
        }

        foreach (int codepage in new[] { 437, 65000 })
        {
            try
            {
                _ = Encoding.GetEncoding(codepage);
                throw new InvalidOperationException($"Accepted unavailable encoding {codepage}.");
            }
            catch (NotSupportedException)
            {
                Console.WriteLine($"unavailable encoding {codepage}");
            }
        }

        foreach (int codepage in new[] { -1, 65536 })
        {
            try
            {
                _ = Encoding.GetEncoding(codepage);
                throw new InvalidOperationException($"Accepted out-of-range encoding {codepage}.");
            }
            catch (ArgumentOutOfRangeException)
            {
                Console.WriteLine($"out-of-range encoding {codepage}");
            }
        }

        try
        {
            _ = Encoding.GetEncoding(42);
            throw new InvalidOperationException("Accepted reserved encoding 42.");
        }
        catch (ArgumentException error) when (error.GetType() == typeof(ArgumentException))
        {
            Console.WriteLine("reserved encoding 42");
        }
    }

    private static void CheckInvalidRule(string file, string caseName, string message)
    {
        try
        {
            _ = ReadBonus(file);
        }
        catch (FormatException error) when (error.Message == message)
        {
            Console.WriteLine("rejected " + caseName);
            return;
        }
        throw new InvalidOperationException("Accepted " + caseName + ".");
    }

    private static int ReadBonus(string file)
    {
        using var compressed = new MemoryStream(File.ReadAllBytes(file));
        using var zip = new ZipInputStream(compressed);
        ZipEntry entry;
        do
        {
            entry = zip.GetNextEntry() ?? throw new FormatException("The archive has no pickup rule.");
        }
        while (entry.Name != RuleEntry);

        // One extra byte lets the guest distinguish an overlong rule from an exact-sized rule.
        var bytes = new byte[MaxRuleBytes + 1];
        int length = 0;
        while (length < bytes.Length)
        {
            int read = zip.Read(bytes, length, bytes.Length - length);
            if (read == 0)
            {
                break;
            }
            length += read;
        }
        if (length > MaxRuleBytes)
        {
            throw new FormatException("The decompressed pickup rule exceeds 64 bytes.");
        }

        string text = Encoding.UTF8.GetString(bytes, 0, length);
        if (!text.StartsWith(Prefix, StringComparison.Ordinal) || !text.EndsWith('\n') ||
            !int.TryParse(text.Substring(Prefix.Length, text.Length - Prefix.Length - 1),
                NumberStyles.None, CultureInfo.InvariantCulture, out int bonus) || bonus > 15)
        {
            throw new FormatException("Expected a coins-v1 pickup bonus between 0 and 15.");
        }
        return bonus;
    }
}
