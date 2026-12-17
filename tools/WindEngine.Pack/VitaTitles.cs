using System.IO.Compression;
using System.Text;

namespace WindEngine.Build;

internal static class VitaTitles
{
    private sealed record Field(ushort Type, int Length, byte[] Buffer);

    internal static void Localize(string settings, string path)
    {
        var titles = AppTitles.Read(AppMetadata.Settings(settings));
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(path, temp);
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Update))
            {
                var entry = zip.GetEntry("sce_sys/param.sfo") ?? throw new InvalidDataException("Missing Vita param.sfo.");
                using var data = entry.Open();
                var fields = Read(data);
                // SceSystemParamLang order from the Vita SDK.
                string[] languages = ["ja", "en-US", "fr", "es", "de", "it", "nl", "pt-PT", "ru", "ko",
                    "zh-TW", "zh-CN", "fi", "sv", "da", "no", "pl", "pt-BR", "en-GB", "tr"];
                for (int i = 0; i < languages.Length; ++i)
                {
                    string text = AppTitles.Lookup(titles, languages[i]);
                    if (text == null) continue;
                    foreach (string key in new[] { "TITLE", "STITLE" })
                    {
                        var original = fields[key];
                        byte[] buffer = new byte[original.Buffer.Length];
                        if (Encoding.UTF8.GetByteCount(text) >= buffer.Length)
                            throw new InvalidDataException($"Vita {key} for {languages[i]} exceeds {buffer.Length - 1} UTF-8 bytes.");
                        int length = Encoding.UTF8.GetBytes(text, buffer);
                        fields[$"{key}_{i:00}"] = new(original.Type, length + 1, buffer);
                    }
                }
                Write(data, fields);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    private static SortedDictionary<string, Field> Read(Stream data)
    {
        using var reader = new BinaryReader(data, Encoding.UTF8, leaveOpen: true);
        if (reader.ReadUInt32() != 0x46535000 || reader.ReadUInt32() != 0x101)
            throw new InvalidDataException("Unsupported Vita SFO format.");
        int keys = reader.ReadInt32(), values = reader.ReadInt32(), count = reader.ReadInt32();
        var fields = new SortedDictionary<string, Field>(StringComparer.Ordinal);
        for (int i = 0; i < count; ++i)
        {
            data.Position = 20 + 16 * i;
            int key = reader.ReadUInt16();
            ushort type = reader.ReadUInt16();
            int length = reader.ReadInt32(), capacity = reader.ReadInt32(), offset = reader.ReadInt32();
            data.Position = keys + key;
            var name = new StringBuilder();
            for (byte ch = reader.ReadByte(); ch != 0; ch = reader.ReadByte()) name.Append((char)ch);
            data.Position = values + offset;
            if (capacity < length || capacity > data.Length - data.Position) throw new InvalidDataException("Invalid SFO field.");
            fields.Add(name.ToString(), new(type, length, reader.ReadBytes(capacity)));
        }
        return fields;
    }

    private static void Write(Stream data, SortedDictionary<string, Field> fields)
    {
        data.SetLength(0);
        data.Position = 0;
        using var writer = new BinaryWriter(data, Encoding.UTF8, leaveOpen: true);
        int keys = 20 + fields.Count * 16;
        int values = (keys + fields.Keys.Sum(key => key.Length + 1) + 3) & ~3;
        writer.Write(0x46535000);
        writer.Write(0x101);
        writer.Write(keys);
        writer.Write(values);
        writer.Write(fields.Count);
        int keyOffset = 0, valueOffset = 0;
        foreach (var (key, field) in fields)
        {
            writer.Write(checked((ushort)keyOffset));
            writer.Write(field.Type);
            writer.Write(field.Length);
            writer.Write(field.Buffer.Length);
            writer.Write(valueOffset);
            keyOffset += key.Length + 1;
            valueOffset += field.Buffer.Length;
        }
        foreach (string key in fields.Keys) writer.Write(Encoding.ASCII.GetBytes(key + "\0"));
        while (data.Position < values) writer.Write((byte)0);
        foreach (var field in fields.Values) writer.Write(field.Buffer);
    }
}
