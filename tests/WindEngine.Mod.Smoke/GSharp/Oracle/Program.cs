using System.Runtime.InteropServices;
using System.Runtime.Loader;

if (args.Length != 2)
{
    throw new ArgumentException("Pass the .NET 10 and .NET 11 G# guest output directories.");
}

Check(args[0], secondPoints: 4, firstExpected: 27, secondExpected: 28);
Check(args[1], secondPoints: 5, firstExpected: 31, secondExpected: 36);
Console.WriteLine($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}: G# CLR awards matched.");

static void Check(string directory, int secondPoints, int firstExpected, int secondExpected)
{
    var clr = new AssemblyLoadContext("G# oracle", isCollectible: true);
    try
    {
        clr.LoadFromAssemblyPath(Path.GetFullPath(Path.Combine(directory, "Gsharp.Runtime.Values.dll")));
        var guest = clr.LoadFromAssemblyPath(Path.GetFullPath(Path.Combine(directory, "GSharpAwards.dll")));
        var calculate = guest.GetType("GSharpAwards.Awards", throwOnError: true)!
            .GetMethod("Calculate")!.CreateDelegate<Func<int, int, int, int>>();
        const int bonus = 3;
        int first = 14 + calculate(4, 1, bonus);
        int second = secondPoints + 10 + calculate(secondPoints, 2, bonus);
        if (first != firstExpected || second != secondExpected)
        {
            throw new InvalidOperationException($"'{directory}': expected awards {firstExpected}, {secondExpected}, got {first}, {second}.");
        }
        Console.WriteLine($"{guest.ManifestModule.ModuleVersionId}: awards {first}, {second}");
    }
    finally
    {
        clr.Unload();
    }
}
