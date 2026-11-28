namespace WindEngine.Assets;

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
        try
        {
            if (!input.CanRead || !input.CanSeek) throw new IOException("Packaged assets require seekable inputs.");
            return new AssetReadStream(input, 0, input.Length);
        }
        catch { input.Dispose(); throw; }
    }

    internal static void ValidateName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name is "." or ".." || name.Length > 240 ||
            name.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')))
            throw new InvalidDataException($"Invalid asset file name '{name}'.");
    }
}
