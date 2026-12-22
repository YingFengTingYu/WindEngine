#nullable enable annotations
using WindEngine.Assets.Delivery;
using WindEngine.Assets.Storage;
using WindEngine.Resources;

namespace WindEngine.App.Storage;

/// <summary>Host-selected storage for one game. Virtual hosts may supply user data without a filesystem path.</summary>
public sealed class GameStorage(GameUserData userData, string? cacheDirectory, string? contentDirectory)
{
    public GameUserData UserData { get; } = userData ?? throw new ArgumentNullException(nameof(userData));
    public string? CacheDirectory { get; } = cacheDirectory;
    public string? ContentDirectory { get; } = contentDirectory;
    public Func<string, Task>? RestoreCacheFolderAsync { get; init; }

    /// <summary>Host-owned client used for content delivery when the caller does not supply one.</summary>
    public HttpClient? ContentHttpClient { get; set; }

    public static GameStorage InDirectory(string root) => FromRoots(root, root, root);

    public static GameStorage FromRoots(string userRoot, string cacheRoot, string contentRoot) => new(
        new DirectoryUserData(Path.Combine(userRoot, "userdata")), Path.Combine(cacheRoot, "cache"), Path.Combine(contentRoot, "content"));

    public Task<AssetDelivery> OpenContentAsync(string package, string catalogName, IAssetStorage? install,
        AssetNetworkPolicy policy, HttpClient? client = null, Uri? remoteDirectory = null,
        CancellationToken cancellation = default, IEnumerable<AssetDelivery>? importedPackages = null, ResourceSelection? selection = null) =>
        AssetDelivery.OpenSelectedAsync(selection, package, catalogName, install, ContentDirectory, policy, client ?? ContentHttpClient, remoteDirectory, cancellation, importedPackages);

    /// <summary>Use a separate writable snapshot and remote subdirectory for a resource profile.
    /// The installation, if supplied, must already contain assets built for this profile.</summary>
    public Task<AssetDelivery> OpenProfileContentAsync(string profile, string package, string catalogName, IAssetStorage? install,
        AssetNetworkPolicy policy, HttpClient? client = null, Uri? remoteDirectory = null,
        CancellationToken cancellation = default, IEnumerable<AssetDelivery>? importedPackages = null, ResourceSelection? selection = null)
    {
        BclCompat.ThrowIfNullOrEmpty(profile);
        // Prefix reserved device names and distinguish case even on Windows.
        var folder = new System.Text.StringBuilder("p-");
        foreach (char c in profile)
        {
            if (c is >= 'A' and <= 'Z') folder.Append('~');
            else if (c is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_'))
                throw new ArgumentException("Invalid resource profile name.", nameof(profile));
            folder.Append(c);
        }
        if (remoteDirectory != null && (!remoteDirectory.IsAbsoluteUri || !remoteDirectory.AbsolutePath.EndsWith('/')))
            throw new ArgumentException("Expected an absolute remote directory ending in '/'.", nameof(remoteDirectory));
        var remote = remoteDirectory == null ? null : new Uri(remoteDirectory, profile + "/");
        string? cache = string.IsNullOrEmpty(ContentDirectory) ? null : Path.Combine(ContentDirectory, "profiles", folder.ToString());
        return AssetDelivery.OpenSelectedAsync(selection, package, catalogName, install, cache, policy, client ?? ContentHttpClient,
            remote, cancellation, importedPackages);
    }
}

/// <summary>Durable small-file storage. A successful Write publishes the whole value.</summary>
public abstract class GameUserData
{
    // Coordinate the read, backup and publish sequence across wrappers over the same storage.
    internal static readonly SystemLock SaveWriters = new();

    /// <summary>The decoder returns null for invalid data and must have no side effects.</summary>
    public GameSave<T> OpenSave<T>(string name, Func<ReadOnlyMemory<byte>, T?> decode) where T : class
    {
        ValidateName(name);
        ValidateName(name + ".bak");
        ValidateName(name + ".corrupt-" + new string('0', 32));
        return new GameSave<T>(this, name, decode);
    }

    public abstract byte[]? Read(string name);
    public abstract void Write(string name, ReadOnlySpan<byte> bytes);

    public virtual bool Exists(string name) => Read(name) != null;

    /// <summary>Deletes one file. Returns false if it was already absent.</summary>
    public virtual bool Delete(string name) => throw new NotSupportedException("This storage cannot delete files.");

    /// <summary>Returns an ordinally sorted snapshot of complete relative names under a directory, including its descendants.</summary>
    public virtual IReadOnlyList<string> Enumerate(string directory = "") =>
        throw new NotSupportedException("This storage cannot list files.");

    protected static string DirectoryPrefix(string directory)
    {
        if (directory == "") return "";
        ValidateName(directory);
        return directory + "/";
    }

    protected static void ValidateName(string name)
    {
        BclCompat.ThrowIfNullOrEmpty(name);
        foreach (var part in name.Split('/')) LooseAssetStorage.ValidateName(part);
    }
}

public sealed class DirectoryUserData(string directory) : GameUserData
{
    public string DirectoryPath { get; } = directory ?? throw new ArgumentNullException(nameof(directory));

    public override bool Exists(string name)
    {
        ValidateName(name);
        return File.Exists(Path.Combine(DirectoryPath, name));
    }

    public override bool Delete(string name)
    {
        ValidateName(name);
        string path = Path.Combine(DirectoryPath, name);
        if (!File.Exists(path) || HasLinkedParent(name)) return false;
        File.Delete(path);
        return true;
    }

    public override IReadOnlyList<string> Enumerate(string directory = "")
    {
        string prefix = DirectoryPrefix(directory);
        var files = new List<string>();
        if (HasLinkedParent(prefix)) return files;
        var pending = new Stack<string>();
        pending.Push(prefix);
        while (pending.Count != 0)
        {
            string parent = pending.Pop();
            string path = Path.Combine(DirectoryPath, parent);
            if (!Directory.Exists(path)) continue;
            foreach (string entry in Directory.GetFileSystemEntries(path))
            {
                string leaf = Path.GetFileName(entry);
                try { LooseAssetStorage.ValidateName(leaf); }
                catch (InvalidDataException) { continue; }
                FileAttributes attributes = new FileInfo(entry).Attributes;
                if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
                if ((attributes & FileAttributes.Directory) != 0) pending.Push(parent + leaf + "/");
                else if (leaf != ".settings.lock" && !IsTemporary(leaf)) files.Add(parent + leaf);
            }
        }
        files.Sort(StringComparer.Ordinal);
        return files;
    }

    private bool HasLinkedParent(string name)
    {
        for (int i = name.IndexOf('/'); i >= 0; i = name.IndexOf('/', i + 1))
        {
            var parent = new DirectoryInfo(Path.Combine(DirectoryPath, name.Substring(0, i)));
            if ((parent.Attributes & FileAttributes.ReparsePoint) != 0) return true;
        }
        return false;
    }

    private static bool IsTemporary(string leaf)
    {
        if (leaf.Length <= 37 || !leaf.EndsWith(".tmp", StringComparison.Ordinal) || leaf[leaf.Length - 37] != '.') return false;
        for (int i = leaf.Length - 36; i < leaf.Length - 4; i++)
            if (leaf[i] is not (>= '0' and <= '9' or >= 'a' and <= 'f')) return false;
        return true;
    }

    internal FileStream LockSettings()
    {
        Directory.CreateDirectory(DirectoryPath);
        // Keep the lock file in place. Unlinking a locked inode could allow a second owner.
        string path = Path.Combine(DirectoryPath, ".settings.lock");
        for (int attempt = 0; ; attempt++)
        {
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException error) when (attempt < 100 && (error.HResult & 0xffff) is 11 or 32 or 33)
            { Thread.Sleep(10); }
        }
    }

    public static void ImportFile(string source, string destination)
    {
        if (!File.Exists(source) || File.Exists(destination)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        try { BclCompat.MoveFile(source, destination); }
        catch (IOException) when (File.Exists(destination) || !File.Exists(source)) { }
    }

    public override byte[]? Read(string name)
    {
        ValidateName(name);
        try
        {
            // A concurrent settings writer can atomically replace the file while this
            // reader finishes reading the previous generation through its open handle.
            using var stream = new FileStream(Path.Combine(DirectoryPath, name), FileMode.Open,
                FileAccess.Read, FileShare.Read | FileShare.Delete);
            var bytes = new byte[checked((int)stream.Length)];
            stream.ReadExactly(bytes);
            return bytes;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public override void Write(string name, ReadOnlySpan<byte> bytes)
    {
        ValidateName(name);
        string path = Path.Combine(DirectoryPath, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(bytes);
                file.Flush(true);
            }
            BclCompat.MoveFile(temporary, path, true);
        }
        finally { File.Delete(temporary); }
    }
}

/// <summary>Small-file adapter for platforms with a persistent key/value store.</summary>
public sealed class KeyValueUserData : GameUserData
{
    // Registries expose neither keys nor physical deletion. An empty string is a valid empty save.
    private const string Index = "userdata-index";
    private const string Deleted = "!";
    private static readonly SystemLock IndexLock = new();
    private readonly HashSet<string> discovered = new(StringComparer.Ordinal);
    private readonly Func<string, string?> read;
    private readonly Action<string, string> write;

    public KeyValueUserData(IRegistry registry) : this(registry.GetString, (name, value) =>
    {
        registry.SetString(name, value);
        if (!registry.Flush()) throw new IOException("Could not commit user data.");
    }) { }

    // Keep raw user files separate from typed settings on hosts sharing one key/value store.
    internal KeyValueUserData(Func<string, string?> read, Action<string, string> write)
    {
        this.read = read;
        this.write = write;
    }

    public override byte[]? Read(string name)
    {
        ValidateName(name);
        lock (IndexLock)
        {
            if (Value(name) is not { } value) return null;
            discovered.Add(name);
            return Convert.FromBase64String(value);
        }
    }

    private string? Value(string name)
    {
        string? value = read("userdata/" + name);
        return value == Deleted ? null : value;
    }

    public override bool Exists(string name)
    {
        ValidateName(name);
        lock (IndexLock)
        {
            if (Value(name) == null) return false;
            discovered.Add(name);
            return true;
        }
    }

    public override bool Delete(string name)
    {
        ValidateName(name);
        lock (IndexLock)
        {
            if (Value(name) == null) return false;
            write("userdata/" + name, Deleted);
            discovered.Remove(name);
            return true;
        }
    }

    private HashSet<string> Names()
    {
        var names = new HashSet<string>(discovered, StringComparer.Ordinal);
        foreach (string name in (read(Index) ?? "").Split('\n'))
        {
            if (name.Length == 0) continue;
            ValidateName(name);
            names.Add(name);
        }
        return names;
    }

    public override IReadOnlyList<string> Enumerate(string directory = "")
    {
        string prefix = DirectoryPrefix(directory);
        lock (IndexLock)
            return Names().Where(n => n.StartsWith(prefix, StringComparison.Ordinal) && Value(n) != null)
                .OrderBy(n => n, StringComparer.Ordinal).ToArray();
    }

    public override void Write(string name, ReadOnlySpan<byte> bytes)
    {
        ValidateName(name);
        lock (IndexLock)
        {
            // Publish the index first. A failed value write leaves a harmless missing entry.
            var names = Names();
            bool added = names.Add(name);
            if (added || discovered.Count != 0)
            {
                string index = string.Join("\n", names.OrderBy(n => n, StringComparer.Ordinal));
                if (read(Index) != index) write(Index, index);
                discovered.Clear();
            }
            write("userdata/" + name, Convert.ToBase64String(bytes));
        }
    }
}
