#nullable enable
using System.Security.Cryptography;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

[assembly: ModHookExport("leanclr.case", "System.Void", new string[0])]

internal static class ConformanceProbe
{
    private const string LanguageRuntimeDepthPrefix = "language-runtime:";

    // A full language runtime initializes its module tables, then parses and interprets the script.
    internal static bool IsLanguageRuntimeProfile(string name) =>
        name is "language-runtime" or "dlr-suite" || name.StartsWith(LanguageRuntimeDepthPrefix, StringComparison.Ordinal);

    internal static DotNetModBackend CreateLanguageRuntimeBackend(string name)
    {
        const int instructions = 100_000_000;
        // The upstream DLR suite runs hundreds of cases within a single callback.
        var duration = TimeSpan.FromMinutes(name == "dlr-suite" ? 10 : 3);
        var limits = name.StartsWith(LanguageRuntimeDepthPrefix, StringComparison.Ordinal)
            ? new DotNetModLimits(instructions, duration,
                int.Parse(name.AsSpan(LanguageRuntimeDepthPrefix.Length), System.Globalization.CultureInfo.InvariantCulture))
            : new DotNetModLimits(instructions, duration);
        return new DotNetModBackend(limits).WithSystemInformation().WithPackageFileSystem();
    }

    internal static DotNetModBackend CreateExtendedBackend() =>
        new(new DotNetModLimits(5_000_000, TimeSpan.FromSeconds(15)));

    internal static DotNetModBackend WithLibraryFiles(DotNetModBackend backend, List<string> paths)
    {
        if (paths.Count == 0) return backend;
        var files = paths.ToDictionary(path => Path.GetFileName(path), File.ReadAllBytes);
        return backend.WithLibraries(new ModPackage(Path.GetFileName(paths[0]), files));
    }

    internal const string FrameworkIlLibraryPath = "game-libraries/System.Collections.dll";

    // Resolving the framework's IL and reflection metadata on the first call can exhaust
    // the default wall-clock budget before the replay has executed its first 256 instructions.
    internal static DotNetModBackend CreateFrameworkIlBackend() =>
        new(new DotNetModLimits(DotNetModLimits.Default.MaximumInstructions, TimeSpan.FromSeconds(10)));

    internal static void Run(Dictionary<string, byte[]> files) => Run(files, new DotNetModBackend());

    internal static void Run(Dictionary<string, byte[]> files, DotNetModBackend backend, Action? dispatch = null)
    {
        var host = typeof(ConformanceProbe).Assembly;
        using var session = new ModSession(host);
        session.Reload(backend, new ModPackage("Adapter.dll", files));
        if (dispatch != null)
        {
            dispatch();
            return;
        }

        if (!ModDispatch.TryInvoke(host.GetName().Name + ":leanclr.case", null, [],
            (_, _) => throw new InvalidOperationException("No test adapter."), out _))
        {
            throw new InvalidOperationException("No active test callback.");
        }
    }

    internal static void RunFrameworkIl(Dictionary<string, byte[]> files, DotNetModBackend backend, byte[] library,
        Action? dispatch = null)
    {
        string libraryName = Convert.ToHexString(SHA256.HashData(library)) switch
        {
            "07DEDB131E9D8707A8025669F2B394CE512BE868817FD47BC107DC9E8E4645D3" => "System.Collections.dll",
            // The original x64 images from desktop .NET 10.0.15, LeanCLR and desktop .NET 11.0.0.
            "53B5BF64FD79C665ADC58607116D33C4B2BE3AE12E22360267E263E695886E57" or
            "8A98DB9C29E83FF3D09CABBEA80DF0D35EB2D32F534CB27A68A1A1FBB928D10F" or
            "393A66A13F12217D504A863D38648916D096FF8142C63A9F941E9D92F1213711" => "System.Runtime.Numerics.dll",
            _ => throw new InvalidDataException("The replay requires a pinned ReadyToRun framework game library.")
        };

        var modFiles = new Dictionary<string, byte[]>(files) { { libraryName, library } };
        RejectModSuppliedFrameworkLibrary(backend, modFiles, libraryName);
        var gameLibrary = new ModPackage(libraryName, new Dictionary<string, byte[]> { [libraryName] = library });
        Run(files, backend.WithLibraries(gameLibrary), dispatch);
    }

    private static void RejectModSuppliedFrameworkLibrary(DotNetModBackend backend, Dictionary<string, byte[]> files,
        string libraryName)
    {
        try
        {
            Run(files, backend, static () => { });
        }
        catch (Exception error) when (error.GetBaseException() is BadImageFormatException rejected &&
            rejected.Message == $"Expected an IL-only managed image at '{libraryName}'.")
        {
            return;
        }
        throw new InvalidDataException("The pinned ReadyToRun library was accepted as an ordinary mod file.");
    }
}
