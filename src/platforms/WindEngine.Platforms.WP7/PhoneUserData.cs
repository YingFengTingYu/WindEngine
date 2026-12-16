using System;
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

        public override byte[] Read(string name)
        {
            lock (gate)
            {
                using var store = IsolatedStorageFile.GetUserStoreForApplication();
                string path = FileName(name);
                if (!store.FileExists(path))
                {
                    if (store.FileExists(path + ".bak")) path += ".bak";
                    else
                    {
                        // Early XNA application builds used encoded keys in the same isolated store.
                        path = "test-" + Convert.ToBase64String(Encoding.UTF8.GetBytes(name)).Replace('/', '_');
                        if (!store.FileExists(path)) return null;
                    }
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
