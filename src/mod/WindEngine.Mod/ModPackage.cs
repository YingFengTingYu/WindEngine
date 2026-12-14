using System.Text;

namespace WindEngine.Mod
{

    /// <summary>A snapshot of files supplied by the game for one mod. Paths use '/' and are case-sensitive.</summary>
    public sealed class ModPackage
    {
        private static readonly UTF8Encoding Utf8 = new(false, true);
        private readonly Dictionary<string, byte[]> files = new(StringComparer.Ordinal);

        public ModPackage(string entryPoint, IReadOnlyDictionary<string, byte[]> files)
        {
            ValidatePath(entryPoint);
            PortableLibraryCompat.ThrowIfNull(files);
            foreach (var (path, contents) in files)
            {
                ValidatePath(path);
                PortableLibraryCompat.ThrowIfNull(contents);
                this.files.Add(path, (byte[])contents.Clone());
            }
            if (!this.files.ContainsKey(entryPoint))
            {
                throw new FileNotFoundException($"Missing mod entry point '{entryPoint}'.", entryPoint);
            }

            EntryPoint = entryPoint;
        }

        public string EntryPoint { get; }
        public IReadOnlyCollection<string> Paths => files.Keys;

        public static ModPackage FromText(string name, string source) =>
            new(name, new Dictionary<string, byte[]> { [name] = Utf8.GetBytes(source) });

        public ReadOnlyMemory<byte> ReadBytes(string path)
        {
            ValidatePath(path);
            return files.TryGetValue(path, out var data) ? data :
                throw new FileNotFoundException($"Missing mod file '{path}'.", path);
        }

        public string ReadText(string path)
        {
            var bytes = ReadBytes(path).Span;
            if (bytes.StartsWith(Encoding.UTF8.Preamble))
            {
                bytes = bytes[Encoding.UTF8.Preamble.Length..];
            }

            return Utf8.GetString(bytes);
        }

        private static void ValidatePath(string path)
        {
            PortableLibraryCompat.ThrowIfNullOrWhiteSpace(path);
            if (path.Contains('\\') || path.Contains(':') || path.Any(char.IsControl) ||
                path.Split('/').Any(segment => segment is "" or "." or ".."))
            {
                throw new ArgumentException($"Expected a package-relative path, got '{path}'.", nameof(path));
            }
        }
    }
}
