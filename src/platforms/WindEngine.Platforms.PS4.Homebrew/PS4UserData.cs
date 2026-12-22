using WindEngine.App.Storage;

namespace WindEngine.Platforms.PS4.Homebrew;

/// <summary>Small-file saves on a writable homebrew mount. All writes use the same
/// lock and staging file so an interrupted write leaves the previous save intact.</summary>
internal sealed class PS4UserData(string root) : GameUserData
{
    private readonly Lock gate = new();
    private readonly string directory = Path.Combine(root, "userdata");
    private readonly string pending = Path.Combine(root, "pending.save");
    private readonly DirectoryUserData files = new(Path.Combine(root, "userdata"));

    public override bool Exists(string name) { lock (gate) return files.Exists(name); }
    public override bool Delete(string name) { lock (gate) return files.Delete(name); }
    public override IReadOnlyList<string> Enumerate(string directory = "") { lock (gate) return files.Enumerate(directory); }

    public override byte[] Read(string name)
    {
        ValidateName(name);
        lock (gate)
        {
            try { return File.ReadAllBytes(Path.Combine(directory, name)); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }
    }

    public override void Write(string name, ReadOnlySpan<byte> bytes)
    {
        ValidateName(name);
        lock (gate)
        {
            string destination = Path.Combine(directory, name);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            using (var file = new FileStream(pending, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                file.Write(bytes);
                file.Flush(true);
            }
            File.Move(pending, destination, overwrite: true);
        }
    }
}
