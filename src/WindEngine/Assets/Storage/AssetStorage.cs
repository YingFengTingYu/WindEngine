namespace WindEngine.Assets.Storage;

/// <summary>Opens a fresh cursor pinned to the selected version. The caller owns the returned stream.</summary>
public interface IAssetStorage
{
    bool WorkerSafe => false;
    Stream OpenRead(string name);
}

public sealed class LooseAssetStorage(Func<string, Stream> open) : IAssetStorage
{
    public bool WorkerSafe { get; init; }
    public LooseAssetStorage(string directory) : this(name => OpenFile(Path.Combine(directory, name))) { WorkerSafe = true; }

    internal static FileStream OpenFile(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

    public Stream OpenRead(string name)
    {
        ValidateName(name);
        Stream input = open(name);
        long length;
        try
        {
            if (!input.CanRead || !input.CanSeek) throw new IOException("Packaged assets require seekable inputs.");
            length = input.Length;
        }
        catch { input.Dispose(); throw; }
        return new AssetReadStream(input, 0, length);
    }

    internal static void ValidateName(string name)
    {
        BclCompat.ThrowIfNullOrWhiteSpace(name);
        if (name is "." or ".." || name.Length > 240 ||
            name.Any(c => !(BclCompat.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')))
            throw new InvalidDataException($"Invalid asset file name '{name}'.");
    }
}

internal static class AssetStorage
{
    internal static IAssetStorage OpenInstalled(Func<string, Stream> open, bool workerSafe)
    {
        if (open != null)
            return new LooseAssetStorage(name => open("wind-assets/" + name)) { WorkerSafe = workerSafe };
#if WINDENGINE_WP7
        throw new NotSupportedException("Supply an installed asset stream factory on Windows Phone.");
#else
        var path = FindApplicationFile("Game.content");
        if (File.Exists(path)) return new ContentArchive(path);
        return new LooseAssetStorage(name => LooseAssetStorage.OpenFile(FindApplicationFile("wind-assets/" + name)))
            { WorkerSafe = true };
#endif
    }

#if !WINDENGINE_WP7
    private static string FindApplicationFile(string path)
    {
        string file = Path.Combine(AppContext.BaseDirectory, path);
        // A self-extracting single-file app has its base directory in the extraction cache.
        // Its external resources are deployed next to the executable.
        if (!File.Exists(file) && BclCompat.ProcessPath is string executable)
        {
            string alongsideExecutable = Path.Combine(Path.GetDirectoryName(executable)!, path);
            if (File.Exists(alongsideExecutable)) file = alongsideExecutable;
        }
        return file;
    }
#endif
}
