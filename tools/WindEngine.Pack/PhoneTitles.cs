using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace WindEngine.Build;

// The WP7 shell loads native string tables as data, independently of the managed XNA assemblies.
internal static class PhoneTitles
{
    // Phone display locales use four-digit Windows language IDs in the XAP file names.
    private static readonly (string Tag, string Id)[] Locales =
    [
        ("cs-CZ", "0405"), ("da-DK", "0406"), ("de-DE", "0407"), ("el-GR", "0408"),
        ("en-US", "0409"), ("en-GB", "0809"), ("es-ES", "0c0a"), ("es-MX", "080a"),
        ("fi-FI", "040b"), ("fr-FR", "040c"), ("fr-CA", "0c0c"), ("hu-HU", "040e"),
        ("it-IT", "0410"), ("ja-JP", "0411"), ("ko-KR", "0412"), ("nb-NO", "0414"),
        ("nl-NL", "0413"), ("pl-PL", "0415"), ("pt-BR", "0416"), ("pt-PT", "0816"),
        ("ru-RU", "0419"), ("sv-SE", "041d"), ("tr-TR", "041f"),
        ("zh-CN", "0804"), ("zh-TW", "0404"), ("zh-HK", "0c04")
    ];

    internal static string Generate(string root, string fallback, Dictionary<string, string> titles)
    {
        var files = new List<string>();
        Write("AppResLib.dll", fallback);
        foreach (var (tag, id) in Locales)
        {
            var label = AppTitles.Lookup(titles, tag);
            if (label != null) Write($"AppResLib.dll.{id}.mui", label);
        }
        return string.Join("\n", files);

        void Write(string name, string label)
        {
            var image = new BlobBuilder();
            new StringLibrary(label).Serialize(image);
            File.WriteAllBytes(Path.Combine(root, name), image.ToArray());
            files.Add(name);
        }
    }

    // A resource-only PE with no entry point, imports, or executable sections. No VC++ toolchain needed.
    private sealed class StringLibrary(string title) : PEBuilder(
        new PEHeaderBuilder(machine: Machine.I386,
            imageCharacteristics: Characteristics.Dll | Characteristics.ExecutableImage | Characteristics.Bit32Machine),
        _ => default)
    {
        private readonly PEDirectoriesBuilder directories = new();
        protected override PEDirectoriesBuilder GetDirectories() => directories;
        protected override ImmutableArray<Section> CreateSections() =>
            [new Section(".rsrc", SectionCharacteristics.ContainsInitializedData | SectionCharacteristics.MemRead)];

        protected override BlobBuilder SerializeSection(string name, SectionLocation location)
        {
            var section = new BlobBuilder();
            // IMAGE_RESOURCE_DIRECTORY: type RT_STRING -> block -> neutral language -> data.
            Directory(1);
            section.WriteUInt32(6);
            Subdirectory(24);
            Directory(2);
            section.WriteUInt32(100 / 16 + 1);
            Subdirectory(56);
            section.WriteUInt32(200 / 16 + 1);
            Subdirectory(80);
            Language(104);
            Language(120);
            var app = new BlobWriter(section.ReserveBytes(16));
            var tile = new BlobWriter(section.ReserveBytes(16));
            Table(app, 100);
            Table(tile, 200);
            directories.ResourceTable = new DirectoryEntry(location.RelativeVirtualAddress, section.Count);
            return section;

            void Directory(ushort count)
            {
                section.WriteBytes(0, 14);
                section.WriteUInt16(count);
            }
            void Subdirectory(uint offset) => section.WriteUInt32(0x80000000u | offset);
            void Language(uint dataOffset)
            {
                Directory(1);
                section.WriteUInt32(0);
                section.WriteUInt32(dataOffset);
            }
            void Table(BlobWriter entry, int id)
            {
                int start = section.Count;
                for (int i = 0; i < 16; i++)
                {
                    string value = i == id % 16 ? title : "";
                    section.WriteUInt16(checked((ushort)value.Length));
                    section.WriteUTF16(value);
                }
                entry.WriteInt32(location.RelativeVirtualAddress + start);
                entry.WriteInt32(section.Count - start);
                entry.WriteInt64(0);
                section.Align(4);
            }
        }
    }
}
