#nullable enable annotations
namespace WindEngine.App.Storage;

public enum SaveSource
{
    Missing,
    Primary,
    Backup,
    Corrupt
}

/// <summary>One game-defined save with a last known good generation. No header is added.</summary>
public sealed class GameSave<T> where T : class
{
    private readonly GameUserData storage;
    private readonly string name;
    private readonly string backup;
    private readonly Func<ReadOnlyMemory<byte>, T?> decode;

    internal GameSave(GameUserData storage, string name, Func<ReadOnlyMemory<byte>, T?> decode)
    {
        this.storage = storage;
        this.name = name;
        backup = name + ".bak";
        this.decode = decode ?? throw new ArgumentNullException(nameof(decode));
    }

    /// <summary>Reading never changes either generation. Storage and decoder exceptions propagate.</summary>
    public T? Read(out SaveSource source)
    {
        lock (GameUserData.SaveWriters)
        {
            byte[]? current = storage.Read(name);
            if (current != null && decode(current) is { } value)
            {
                source = SaveSource.Primary;
                return value;
            }

            byte[]? previous = storage.Read(backup);
            if (previous != null && decode(previous) is { } recovered)
            {
                source = SaveSource.Backup;
                return recovered;
            }
            source = current == null && previous == null ? SaveSource.Missing : SaveSource.Corrupt;
            return null;
        }
    }

    /// <summary>Rejects invalid input and preserves a damaged generation before replacing it.</summary>
    public void Write(ReadOnlySpan<byte> bytes)
    {
        byte[] next = bytes.ToArray();
        if (decode(next) == null) throw new InvalidDataException("Invalid save data: " + name);
        lock (GameUserData.SaveWriters)
        {
            byte[]? current = storage.Read(name);
            if (current != null)
            {
                if (decode(current) == null) Preserve(current);
                else
                {
                    byte[]? previous = storage.Read(backup);
                    if (previous != null && decode(previous) == null) Preserve(previous);
                    storage.Write(backup, current);
                }
            }
            storage.Write(name, next);
        }
    }

    private void Preserve(byte[] bytes) => storage.Write(name + ".corrupt-" + Guid.NewGuid().ToString("N"), bytes);

    /// <summary>Deletes both generations, leaving any archived corrupt files untouched.</summary>
    public bool Delete()
    {
        lock (GameUserData.SaveWriters)
        {
            bool existed = storage.Delete(backup);
            return storage.Delete(name) || existed;
        }
    }
}
