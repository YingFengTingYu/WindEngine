using WindEngine.App.Storage;
using WindEngine;

internal static class GameStorageTests
{
    internal static void FileOperations()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var memory = new MemoryRegistry();
            CheckStore(() => new DirectoryUserData(root.FullName));
            CheckStore(() => new FixedSizeUserData(Path.Combine(root.FullName, "fixed"), 4096));
            CheckStore(() => new KeyValueUserData(memory));
            memory.SetString("userdata/old.bin", "AQ==");
            var adapter = new KeyValueUserData(memory);
            Check(adapter.Read("old.bin") is [1] && adapter.Enumerate().Contains("old.bin"));
            adapter.Write("new.bin", []);
            Check(new KeyValueUserData(memory).Enumerate().Contains("old.bin"));
        }
        finally { root.Delete(true); }

        static void CheckStore(Func<GameUserData> open)
        {
            var s = open();
            Check(!s.Delete("missing") && !s.Exists("missing") && s.Enumerate("missing").Count == 0);
            s.Write("slot/z", [1]);
            s.Write("slot/deep/file", []);
            s.Write("slot2/other", [2]);
            var names = open().Enumerate("slot");
            Check(names.SequenceEqual(["slot/deep/file", "slot/z"]));
            Check(s.Exists("slot/deep/file") && open().Read("slot/deep/file") is []);
            Check(s.Delete("slot/deep/file") && !open().Delete("slot/deep/file"));
            Check(!s.Exists("slot/deep/file") && s.Read("slot/deep/file") == null && names.Count == 2);
            Check(open().Enumerate().SequenceEqual(["slot/z", "slot2/other"]));
            s.Write("slot/deep/file", [7]);
            Check(open().Read("slot/deep/file") is [7]);
            foreach (var invalid in new Action[] { () => s.Exists("../a"), () => s.Delete("../a"), () => s.Enumerate("../a") })
                try { invalid(); throw new Exception("Traversal accepted"); } catch (InvalidDataException) { }
        }
    }

    internal static void SaveRecovery()
    {
        var data = new KeyValueUserData(new MemoryRegistry());
        var save = data.OpenSave("p/a", bytes => bytes.Span is [1, _] ? bytes.ToArray() : null);
        Check(save.Read(out var source) == null && source == SaveSource.Missing);
        save.Write([1, 2]);
        save.Write([1, 3]);
        Check(save.Read(out source) is [1, 3] && source == SaveSource.Primary && data.Read("p/a.bak") is [1, 2]);
        data.Write("p/a", [7]);
        Check(save.Read(out source) is [1, 2] && source == SaveSource.Backup && data.Read("p/a") is [7]);
        try { save.Write([2]); throw new Exception("Invalid save allowed"); } catch (InvalidDataException) { }
        Check(data.Enumerate().Count == 2 && data.Read("p/a") is [7]);
        save.Write([1, 4]);
        Check(data.Read(data.Enumerate().Single(k => k.StartsWith("p/a.corrupt-"))) is [7]);
        Check(data.Read("p/a.bak") is [1, 2]);
        data.Delete("p/a");
        Check(save.Read(out source) is [1, 2] && source == SaveSource.Backup);
        data.Write("p/a.bak", []);
        Check(save.Read(out source) == null && source == SaveSource.Corrupt);
        save.Write([1, 5]);
        save.Write([1, 6]);
        Check(data.Enumerate().Count == 4 && data.Read("p/a.bak") is [1, 5]);
        Check(save.Delete() && !save.Delete() && save.Read(out source) == null && source == SaveSource.Missing);

        var limited = new LimitedStore();
        foreach (bool acceptPrimary in new[] { false, true })
        {
            var full = limited.OpenSave("settings.json", b => acceptPrimary || b.Span is [1] ? "ok" : null);
            try { full.Write([1]); throw new Exception("Ignored failure to preserve previous data"); } catch (IOException) { }
            Check(limited.PrimaryWrites == 0);
        }
    }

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

            var settingsPath = Path.Combine(root, "settings.json");
            File.WriteAllText(settingsPath, """{"language":"zh-Hans"}""");
            var empty = new UserDataRegistry(user);
            Check(empty.GetString("language") == null && File.Exists(settingsPath));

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

    internal static void RegistryTypes()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            IRegistry Open() => new UserDataRegistry(new DirectoryUserData(directory.FullName));
            var memory = new MemoryRegistry();
            CheckTypes(memory, () => memory);
            Check(new MemoryRegistry().GetString("empty") == null);
            CheckTypes(Open(), Open);

            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            TextRegistry Text() => new(key => values.GetValueOrDefault(key), (key, value) => values[key] = value);
            CheckTypes(Text(), Text);
            Text().SetString("tag", "i:123");
            Check(Text().GetString("tag") == "i:123" && Text().GetInt("tag") == null);
        }
        finally { directory.Delete(true); }
    }

    private static void CheckTypes(IRegistry registry, Func<IRegistry> reopen)
    {
        Check(registry.GetBool("absent") == null && registry.GetInt("absent") == null &&
            registry.GetString("absent") == null && registry.GetDouble("absent") == null);
        registry.SetString("empty", "");
        registry.SetString("text", "123");
        registry.SetBool("sound", false);
        registry.SetInt("level", 0);
        registry.SetDouble("scale", 1.0);
        registry.SetDouble("volume", 0.375);
        Check(registry.Flush());
        foreach (var copy in new[] { registry, reopen() })
        {
            Check(copy.GetString("empty") == "" && copy.GetString("text") == "123" && copy.GetInt("text") == null);
            Check(copy.GetBool("sound") == false && copy.GetInt("sound") == null && copy.GetString("sound") == null);
            Check(copy.GetInt("level") == 0 && copy.GetDouble("level") == null);
            Check(copy.GetDouble("scale") == 1.0 && copy.GetInt("scale") == null && copy.GetDouble("volume") == 0.375);
        }
        registry.SetInt("text", 123);
        Check(reopen().GetString("text") == null && reopen().GetInt("text") == 123);
    }

    internal static void RegistryRecovery()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var storage = new DirectoryUserData(dir.FullName);
            UserDataRegistry Open() => new(new DirectoryUserData(dir.FullName));
            var first = Open();
            var second = Open();
            new KeyValueUserData(first).Write("slots/one", [0, 1, 127, 128, 255]);
            second.SetBool("sound", true);
            Check(new KeyValueUserData(second).Read("slots/one") is [0, 1, 127, 128, 255]);
            first.SetString("language", "zh-CN");
            Check(first.GetBool("sound") == true);
            Parallel.For(0, 8, i => Open().SetInt("player" + i, i));
            var active = Open();
            for (int i = 0; i < 8; i++) Check(active.GetInt("player" + i) == i);

            // Reads use the previous valid document without altering the damaged one.
            byte[] broken = "{\"sound\":"u8.ToArray();
            storage.Write("settings.json", broken);
            var restored = Open();
            Check(restored.GetString("language") == "zh-CN");
            Check(new KeyValueUserData(restored).Read("slots/one") is [0, 1, 127, 128, 255]);
            Check(storage.Read("settings.json").AsSpan().SequenceEqual(broken));
            restored.SetBool("sound", false);
            Check(File.ReadAllBytes(Directory.GetFiles(dir.FullName, "settings.corrupt-*.json").Single()).SequenceEqual(broken));
            Check(Open().GetBool("sound") == false);
            Check(new KeyValueUserData(Open()).Read("slots/one") is [0, 1, 127, 128, 255]);

            // A truncated or non-object document with no backup cannot be overwritten
            // when the provider refuses to preserve it.
            var limited = new LimitedStore();
            var registry = new UserDataRegistry(limited);
            Check(registry.GetInt("test") == null);
            try { registry.SetInt("test", 1); throw new Exception("Overwrote unrecoverable settings."); }
            catch (IOException) { }
            Check(registry.GetInt("test") == null && limited.PrimaryWrites == 0);
            storage.Write("settings.json", "{\"key\":1,\"key\":2}"u8);
            Check(Open().GetString("language") == "zh-CN");
        }
        finally { dir.Delete(true); }
    }

    internal static void RegistryTextRecovery()
    {
        // JsonNode defers decoding keys and string values until they are accessed.
        byte[] invalidUtf8 = """{"text":"?"}"""u8.ToArray();
        invalidUtf8[Array.IndexOf(invalidUtf8, (byte)'?')] = 0xff;
        byte[][] samples =
        [
            invalidUtf8,
            """{"\uDC01":false}"""u8.ToArray(),
            """{"text":"\uD800"}"""u8.ToArray(),
            """{"unknown":[{"text":"\uD800"}]}"""u8.ToArray()
        ];
        foreach (byte[] broken in samples)
        {
            var dir = Directory.CreateTempSubdirectory();
            try
            {
                var storage = new DirectoryUserData(dir.FullName);
                storage.Write("settings.json.bak", """{"text":"存档\uD83D\uDE80"}"""u8);
                storage.Write("settings.json", broken);
                var recovered = new UserDataRegistry(storage);
                Check(recovered.GetString("text") == "存档\U0001F680");
                Check(storage.Read("settings.json").AsSpan().SequenceEqual(broken));
                recovered.SetInt("round", 4);
                var saved = new UserDataRegistry(storage);
                Check(saved.GetString("text") == "存档\U0001F680" && saved.GetInt("round") == 4);
                var backup = Directory.GetFiles(dir.FullName, "settings.corrupt-*.json").Single();
                Check(File.ReadAllBytes(backup).SequenceEqual(broken));
            }
            finally { dir.Delete(true); }
        }
    }

    private sealed class LimitedStore : GameUserData
    {
        internal int PrimaryWrites;
        public override byte[] Read(string name) => name == "settings.json" ? "[]"u8.ToArray() : null;
        public override void Write(string name, ReadOnlySpan<byte> bytes)
        {
            if (name != "settings.json") throw new IOException("No space for a backup.");
            PrimaryWrites++;
        }
    }

    private static void Check(bool ok)
    {
        if (!ok) throw new InvalidOperationException("Storage regression");
    }
}
