using WindEngine.Assets.Storage;
using System.Security.Cryptography;
using System.Text;

internal static class AssetStorageTests
{
    internal static void Portable()
    {
        string directory = Directory.CreateTempSubdirectory().FullName;
        string path = Path.Combine(directory, "Game.content");
        try
        {
            var files = new Dictionary<string, byte[]> { ["map"] = "abc"u8.ToArray(), ["catalog"] = "old"u8.ToArray() };
            var sources = new LooseAssetStorage(name => new MemoryStream(files[name], writable: true));
            Dictionary<string, string> Hashes() => files.ToDictionary(p => p.Key, p => Convert.ToHexStringLower(SHA256.HashData(p.Value)));
            ContentArchive.Publish(path, Hashes(), sources);
            using var old = new ContentArchive(path);
            using var first = old.OpenRead("map");
            using var second = old.OpenRead("map");
            using var version = old.OpenRead("catalog");
            old.Dispose();
            if (first.CanWrite || first.ReadByte() != 'a' || first.ReadByte() != 'b' || second.ReadByte() != 'a') throw new Exception();
            try { first.WriteByte(0); throw new Exception(); } catch (NotSupportedException) { }
            try { first.Seek(1, SeekOrigin.End); throw new Exception(); } catch (IOException) { }
            files["catalog"] = "new"u8.ToArray();
            var wrong = Hashes();
            files["art"] = new byte[145000];
            wrong["art"] = new string('0', 64);
            try { ContentArchive.Publish(path, wrong, sources); throw new Exception(); } catch (InvalidDataException) { }
            using (var afterFailure = new ContentArchive(path))
            using (var live = afterFailure.OpenRead("catalog"))
                if (live.ReadByte() != 'o') throw new Exception("Incomplete content commit became visible.");
            ContentArchive.Publish(path, Hashes(), sources);
            long size = new FileInfo(path).Length;
            ContentArchive.Publish(path, Hashes(), sources);
            if (new FileInfo(path).Length != size || version.ReadByte() != 'o') throw new Exception("Changed snapshot or repeated commit.");
            using var current = new ContentArchive(path);
            using var updated = current.OpenRead("catalog");
            if (updated.ReadByte() != 'n' || !current.Names.Contains("art")) throw new Exception();
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
