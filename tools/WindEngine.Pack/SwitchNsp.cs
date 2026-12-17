using System.Diagnostics;
using System.Text.Json;

namespace WindEngine.Build;

// The libnx SDK creates a fresh nsp-* staging directory and calls WindSwitchNspPacker there.
// Localize control.nacp at that boundary, before hacBrewPack builds the control archive.
internal static class SwitchNsp
{
    private const string Config = "wind-nsp.json";
    private sealed record Settings(string Packer, string Titles);

    internal static void Prepare(string work, string titles, string packer)
    {
        // Resolve relative paths and PATH here, while still in the project directory.
        if (Path.GetDirectoryName(packer) == "")
            packer = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
                .Where(dir => dir.Length > 0).Select(dir => Path.Combine(dir.Trim('"'), packer))
                .FirstOrDefault(File.Exists) ?? packer;
        packer = Path.GetFullPath(packer);
        if (!File.Exists(packer)) throw new FileNotFoundException("Install hacBrewPack or set WindSwitchNspPacker.");
        var translations = AppTitles.Read(AppMetadata.Settings(titles));
        AppTitles.LocalizeNacp(new byte[0x4000], translations); // Report invalid names before the SDK suppresses output.
        Directory.CreateDirectory(work);
        File.WriteAllText(Path.Combine(work, Config), JsonSerializer.Serialize(new Settings(packer, Path.GetFullPath(titles))));
    }

    internal static int Pack(string[] args)
    {
        var stage = new DirectoryInfo(Environment.CurrentDirectory);
        if (!stage.Name.StartsWith("nsp-", StringComparison.Ordinal) ||
            !string.Equals(stage.FullName, Path.GetFullPath(args[1]), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Expected the libnx NSP staging directory.");
        var options = JsonSerializer.Deserialize<Settings>(File.ReadAllText(Path.Combine(stage.Parent.FullName, Config)));
        if (!Path.IsPathFullyQualified(options.Packer) ||
            string.Equals(options.Packer, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Invalid NSP packer.");
        string path = Path.Combine(stage.FullName, "control", "control.nacp");
        var control = File.ReadAllBytes(path);
        AppTitles.LocalizeNacp(control, AppTitles.Read(AppMetadata.Settings(options.Titles)));
        File.WriteAllBytes(path, control);

        // Keep all SDK arguments intact. Never log arguments or capture key material.
        var start = new ProcessStartInfo(options.Packer) { UseShellExecute = false };
        foreach (string arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start);
        process.WaitForExit();
        return process.ExitCode;
    }
}
