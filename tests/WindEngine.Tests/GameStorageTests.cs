using WindEngine.App.Storage;
using WindEngine;

internal static class GameStorageTests
{
    internal static void Run()
    {
        string root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var game = GameStorage.InDirectory(root);
            var user = (DirectoryUserData)game.UserData;
            string legacy = Path.Combine(root, "old.json");
            File.WriteAllText(legacy, "first");
            string path = Path.Combine(user.DirectoryPath, "profiles", "one.json");
            DirectoryUserData.ImportFile(legacy, path);
            File.WriteAllText(legacy, "older");
            DirectoryUserData.ImportFile(legacy, path);
            Check(user.Read("profiles/one.json").AsSpan().SequenceEqual("first"u8));
            Check(File.ReadAllText(legacy) == "older");

            Directory.CreateDirectory(game.CacheDirectory);
            Directory.CreateDirectory(game.ContentDirectory);
            File.WriteAllText(Path.Combine(game.ContentDirectory, "catalog"), "mounted");
            Directory.Delete(game.CacheDirectory, true);
            Check(File.Exists(path) && File.Exists(Path.Combine(game.ContentDirectory, "catalog")));
            try { user.Write("../escape", []); throw new Exception("Accepted traversal"); }
            catch (InvalidDataException) { }

            string legacySettings = Path.Combine(root, "settings.json");
            File.WriteAllText(legacySettings, """{"language":"zh-Hans","audio.lowLatency":true}""");
            user.ImportLegacySettings(root);
            Check(!File.Exists(legacySettings) && File.Exists(Path.Combine(root, "userdata", "settings.json")));
            var imported = new UserDataRegistry(user);
            Check(imported.GetString("language") == "zh-Hans" && imported.GetBool("audio.lowLatency") == true);
            File.WriteAllText(legacySettings, "{}");
            user.ImportLegacySettings(root);
            Check(new UserDataRegistry(user).GetBool("audio.lowLatency") == true && File.Exists(legacySettings));

            user.Write("settings.json", "partial"u8);
            var recovered = new UserDataRegistry(user);
            Check(recovered.GetString("language") is null);
            Check(user.Read("settings.json").AsSpan().SequenceEqual("partial"u8));

            string container = Path.Combine(root, "save.bin");
            var fixedSave = new FixedSizeUserData(container, 2048);
            fixedSave.Write("profiles/one", "first"u8);
            fixedSave.Write("profiles/one", "second"u8);
            fixedSave.Write("profiles/two", "new"u8);
            Check(new FileInfo(container).Length == 2048);
            var registry = new UserDataRegistry(fixedSave);
            try { registry.SetString("large", new string('x', 1024)); throw new Exception("Overwrote a full save"); }
            catch (IOException) { }
            Check(registry.GetString("large") is null);
            Check(fixedSave.Read("profiles/two").AsSpan().SequenceEqual("new"u8));
            // Snapshot 4 is in the second half. A torn payload must recover generation 3 in its entirety.
            using (var f = File.OpenWrite(container)) { f.Position = 1024 + 32; f.WriteByte(255); }
            var reopened = new FixedSizeUserData(container, 2048);
            Check(reopened.Read("profiles/one").AsSpan().SequenceEqual("second"u8));
            Check(reopened.Read("profiles/two") is null);
            var settings = new UserDataRegistry(reopened);
            settings.SetBool("enabled", true);
            Check(new UserDataRegistry(reopened).GetBool("enabled") == true);
            Check(new FileInfo(container).Length == 2048);
        }
        finally { Directory.Delete(root, true); }
    }

    private static void Check(bool ok)
    {
        if (!ok) throw new InvalidOperationException("Storage regression");
    }
}
