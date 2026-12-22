#nullable enable annotations
using System.Buffers.Binary;
using System.Text;

namespace WindEngine.App.Storage;

/// <summary>A fixed-size file with two independent snapshots for hosts without a journaled save mount.</summary>
public sealed class FixedSizeUserData : GameUserData
{
    private const int HeaderSize = 32;
    private readonly string path;
    private readonly int size;
    private readonly SystemLock gate = new();

    public FixedSizeUserData(string path, int fileSize)
    {
        if (fileSize < 1024 || (fileSize & 1) != 0) throw new ArgumentOutOfRangeException(nameof(fileSize));
        BclCompat.ThrowIfNullOrWhiteSpace(path);
        this.path = path;
        size = fileSize;
    }

    public override byte[]? Read(string name)
    {
        ValidateName(name);
        lock (gate)
        {
            if (!File.Exists(path)) return null;
            using var file = Open();
            return Load(file).Files.GetValueOrDefault(name);
        }
    }

    public override IReadOnlyList<string> Enumerate(string directory = "")
    {
        string prefix = DirectoryPrefix(directory);
        lock (gate)
        {
            if (!File.Exists(path)) return [];
            using var file = Open();
            return Load(file).Files.Keys.Where(n => n.StartsWith(prefix, StringComparison.Ordinal))
                .OrderBy(n => n, StringComparer.Ordinal).ToArray();
        }
    }

    public override bool Delete(string name) => Update(name, default, true);
    public override void Write(string name, ReadOnlySpan<byte> bytes) => Update(name, bytes, false);

    private bool Update(string name, ReadOnlySpan<byte> bytes, bool delete)
    {
        ValidateName(name);
        lock (gate)
        {
            int limit = size / 2 - HeaderSize;
            if (delete && !File.Exists(path)) return false;
            if (bytes.Length > limit) throw new IOException("User data capacity exceeded.");
            if (Path.GetDirectoryName(path) is { Length: > 0 } directory) Directory.CreateDirectory(directory);
            if (!File.Exists(path)) Initialize();
            using var file = Open();
            var current = Load(file);
            if (delete)
            {
                if (!current.Files.Remove(name)) return false;
            }
            else current.Files[name] = bytes.ToArray();
            using var payload = new MemoryStream();
            using (var writer = new BinaryWriter(payload, Encoding.UTF8, true))
            {
                foreach (var entry in current.Files)
                {
                    writer.Write(entry.Key);
                    writer.Write(entry.Value.Length);
                    writer.Write(entry.Value);
                    if (payload.Length > limit) throw new IOException("User data capacity exceeded.");
                }
            }
            WriteSlot(file, 1 - current.Slot, checked(current.Generation + 1), payload.GetBuffer().AsSpan(0, (int)payload.Length));
            return true;
        }
    }

    private FileStream Open()
    {
        var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        if (file.Length == size) return file;
        file.Dispose();
        throw new InvalidDataException("User data container size differs from its configured size.");
    }

    private void Initialize()
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                file.SetLength(size);
                WriteSlot(file, 0, 1, []);
            }
            try { BclCompat.MoveFile(temp, path); }
            catch (IOException) when (File.Exists(path)) { }
        }
        finally { File.Delete(temp); }
    }

    private static ulong Checksum(long generation, ReadOnlySpan<byte> data)
    {
        ulong value = 14695981039346656037UL ^ (ulong)generation;
        foreach (byte b in BclCompat.ReadOnlyItems(data)) value = unchecked((value ^ b) * 1099511628211UL);
        return value;
    }

    private void WriteSlot(FileStream file, int slot, long generation, ReadOnlySpan<byte> payload)
    {
        long start = slot * (size / 2);
        file.Position = start + HeaderSize;
        file.Write(payload);
        file.Flush(true);
        Span<byte> header = stackalloc byte[HeaderSize];
        header.Clear();
        "WindSave"u8.CopyTo(header);
        BinaryPrimitives.WriteInt64LittleEndian(header[8..], generation);
        BinaryPrimitives.WriteInt32LittleEndian(header[16..], payload.Length);
        BinaryPrimitives.WriteUInt64LittleEndian(header[24..], Checksum(generation, payload));
        file.Position = start;
        file.Write(header);
        file.Flush(true);
    }

    private (int Slot, long Generation, Dictionary<string, byte[]> Files) Load(Stream file)
    {
        int selected = -1;
        long newest = 0;
        byte[] data = null;
        Span<byte> header = stackalloc byte[HeaderSize];
        for (int slot = 0; slot < 2; slot++)
        {
            file.Position = slot * (size / 2);
            file.ReadExactly(header);
            long generation = BinaryPrimitives.ReadInt64LittleEndian(header[8..]);
            int length = BinaryPrimitives.ReadInt32LittleEndian(header[16..]);
            if (!header[..8].SequenceEqual("WindSave"u8) || generation <= newest || length < 0 || length > size / 2 - HeaderSize) continue;
            var payload = new byte[length];
            file.ReadExactly(payload);
            if (Checksum(generation, payload) != BinaryPrimitives.ReadUInt64LittleEndian(header[24..])) continue;
            selected = slot;
            newest = generation;
            data = payload;
        }
        if (selected < 0) throw new InvalidDataException("No valid user data snapshot.");
        using var stream = new MemoryStream(data, false);
        using var reader = new BinaryReader(stream);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        while (stream.Position < stream.Length)
        {
            string key = reader.ReadString();
            ValidateName(key);
            int length = reader.ReadInt32();
            if (length < 0 || length > stream.Length - stream.Position) throw new InvalidDataException("Invalid user data entry.");
            files.Add(key, reader.ReadBytes(length));
        }
        return (selected, newest, files);
    }
}
