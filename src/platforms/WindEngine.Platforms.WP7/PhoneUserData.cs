using System;
using System.Collections.Generic;
using System.IO;
using System.IO.IsolatedStorage;
using System.Text;
using WindEngine.App.Storage;

namespace WindEngine.Platforms.WP7
{
    internal sealed class PhoneUserData : GameUserData
    {
        private readonly object gate = new();

        // Keep application keys separate from the paths used by XNA and the system.
        private static string FileName(string name)
        {
            ValidateName(name);
            return "user-" + BitConverter.ToString(Encoding.UTF8.GetBytes(name));
        }

        public override bool Exists(string name)
        {
            lock (gate)
            {
                string path = FileName(name);
                using var store = IsolatedStorageFile.GetUserStoreForApplication();
                return store.FileExists(path) || store.FileExists(path + ".bak");
            }
        }

        public override bool Delete(string name)
        {
            lock (gate)
            {
                string path = FileName(name);
                using var store = IsolatedStorageFile.GetUserStoreForApplication();
                bool found = false;
                foreach (string item in new[] { path + ".bak", path })
                {
                    if (!store.FileExists(item)) continue;
                    store.DeleteFile(item);
                    found = true;
                }
                return found;
            }
        }

        public override IList<string> Enumerate(string directory = "")
        {
            string prefix = DirectoryPrefix(directory);
            lock (gate)
            {
                using var store = IsolatedStorageFile.GetUserStoreForApplication();
                var files = new HashSet<string>(StringComparer.Ordinal);
                foreach (string key in store.GetFileNames("user-*"))
                {
                    string path = key.EndsWith(".bak", StringComparison.Ordinal) ? key.Substring(0, key.Length - 4) : key;
                    if (path.IndexOf('.') >= 0) continue;
                    string[] hex = path.Substring(5).Split('-');
                    var bytes = new byte[hex.Length];
                    try
                    {
                        for (int i = 0; i < bytes.Length; i++) bytes[i] = Convert.ToByte(hex[i], 16);
                        string name = Encoding.UTF8.GetString(bytes, 0, bytes.Length);
                        if (name.StartsWith(prefix, StringComparison.Ordinal) && FileName(name) == path) files.Add(name);
                    }
                    catch (Exception error) when (error is FormatException or OverflowException or ArgumentException or InvalidDataException) { }
                }
                var result = new List<string>(files);
                result.Sort(StringComparer.Ordinal);
                return result;
            }
        }

        public override byte[] Read(string name)
        {
            lock (gate)
            {
                using var store = IsolatedStorageFile.GetUserStoreForApplication();
                string path = FileName(name);
                if (!store.FileExists(path))
                {
                    if (store.FileExists(path + ".bak")) path += ".bak";
                    else return null;
                }
                using var file = store.OpenFile(path, FileMode.Open, FileAccess.Read);
                using var reader = new BinaryReader(file);
                return reader.ReadBytes(checked((int)file.Length));
            }
        }

        public override void Write(string name, ReadOnlySpan<byte> bytes)
        {
            lock (gate)
            {
                using var store = IsolatedStorageFile.GetUserStoreForApplication();
                string path = FileName(name);
                string backup = path + ".bak";
                string temp = path + ".tmp";
                var data = bytes.ToArray();
                using (var file = store.CreateFile(temp)) file.Write(data, 0, data.Length);
                // An interrupted replacement leaves a readable backup until the next write.
                if (store.FileExists(path))
                {
                    if (store.FileExists(backup)) store.DeleteFile(backup);
                    store.MoveFile(path, backup);
                }
                store.MoveFile(temp, path);
            }
        }
    }
}
