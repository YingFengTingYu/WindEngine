using System.Reflection;
using System.Text;
using WindEngine.Mod;

public static class BenchmarkEntry
{
    private static MethodInfo Lookup(string type, string name)
    {
        var assembly = Assembly.Load("ManagedNet10.Benchmarks");
        var owner = assembly.GetType("ManagedNet10.Benchmarks." + type, true)!;
        return owner.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new MissingMethodException(name);
    }

    [ModCallback("benchmark.header")]
    public static void Header() => Lookup("BenchHostNative", "WriteHeader").Invoke(null, null);

    [ModCallback("benchmark.scaled")]
    public static void Scaled(string name, int iterations, int id) =>
        Lookup("AotBenchmarkHost", "RunOne").Invoke(null, [name, iterations, id]);

    [ModCallback("benchmark.original")]
    public static void Original(string name) => Lookup("AotBenchmarkHost", "Run" + name).Invoke(null, null);

    [ModCallback("benchmark.main")]
    public static void MainEntry() => Lookup("Program", "Main").Invoke(null, null);

    [ModCallback("builder.scalars")]
    public static string Scalars()
    {
        var text = new StringBuilder();
        if (!ReferenceEquals(text.Append(false), text))
        {
            throw new InvalidOperationException("Append lost the receiver.");
        }

        text.Append(' ').Append((sbyte)-4).Append((byte)255).Append((short)-257).Append((ushort)65535)
                    .Append(int.MinValue).Append(uint.MaxValue).Append(long.MinValue).Append(ulong.MaxValue)
                    .Append(3.5f).Append(-17.25d).Append(160.000m).Append((string?)null)
                    .AppendLine((string?)null).AppendLine("end").AppendLine();
        return text.ToString();
    }

    [ModCallback("builder.quota")]
    public static int Quota()
    {
        var text = new StringBuilder(new string('x', 999_999));
        try { text.AppendLine("x"); }
        catch (ArgumentOutOfRangeException)
        {
            try { text.Append(-10); }
            catch (ArgumentOutOfRangeException) { return text.Append(1).ToString().Length; }
        }
        throw new InvalidOperationException("Append exceeded the mod text limit.");
    }
}
