using System.Globalization;
using System.Text;
using WindEngine.Fonts;
using WindEngine.Fonts.OpenType;
using WindEngine.Resources;

namespace WindEngine.Build
{
    public sealed class FontCompiler : IResourceCompiler
    {
        public string Type => "wind.font";
        public int FormatVersion => 1;
        public string CSharpType => "global::WindEngine.Resources.FontAsset";

        public CompiledResource Compile(ResourceBuildInput input)
        {
            byte[] bytes = File.ReadAllBytes(input.SourceFile);
            int faceIndex = int.Parse(input.Properties.GetValueOrDefault("face_index") ?? "0", CultureInfo.InvariantCulture);
            _ = new FontAsset(bytes, faceIndex);
            if (input.Properties.GetValueOrDefault("layout_metrics") != "true")
                return new(input.Id, input.Group, Type, FormatVersion, bytes, input.Properties);

            var tables = new OpenTypeTables(bytes, SfntDirectory.ValidateFont(bytes, faceIndex));
            var layout = new Dictionary<uint, FontTable>();
            foreach (string tag in new[] { "head", "hhea", "hmtx", "vhea", "vmtx", "VORG", "cmap", "maxp", "GDEF", "GPOS", "GSUB", "kern", "fvar" })
                if (!tables[tag].Empty) layout.Add(OpenTypeTables.Tag(tag), tables[tag]);
            if (!tables["CBDT"].Empty && !tables["CBLC"].Empty)
            {
                // Keep bitmap cmap selection, with zero strikes and no image pixels.
                layout[OpenTypeTables.Tag("CBDT")] = new(tables["CBDT"].Bytes[..4]);
                byte[] locations = new byte[8];
                tables["CBLC"].Bytes.Span[..4].CopyTo(locations);
                layout[OpenTypeTables.Tag("CBLC")] = new(locations);
            }
            else
            {
                // Keep the original glyph IDs and advances with empty outlines for every glyph.
                byte[] head = tables["head"].Bytes.ToArray();
                head[50] = head[51] = 0;
                layout[OpenTypeTables.Tag("head")] = new(head);
                layout[OpenTypeTables.Tag("loca")] = new(new byte[2 * (tables["maxp"].U16(4) + 1)]);
                layout[OpenTypeTables.Tag("glyf")] = new(new byte[4]);
            }
            using var compressor = new ZstdSharp.Compressor();
            var properties = new Dictionary<string, string>(input.Properties)
            {
                ["layout_metrics"] = Convert.ToBase64String(compressor.Wrap(FontVariations.PackTables(layout, 0x00010000))),
                ["layout_metrics_version"] = "2"
            };
            return new(input.Id, input.Group, Type, FormatVersion, bytes, properties);
        }
    }

    public sealed class FontStyleCompiler : IResourceCompiler
    {
        public string Type => "wind.fontstyle";
        public int FormatVersion => 1;
        public string CSharpType => "global::WindEngine.Resources.FontStyle";

        public CompiledResource Compile(ResourceBuildInput input)
        {
            FontStyleDefinition definition = FontStyleDefinition.Parse(new UTF8Encoding(false, true).GetString(File.ReadAllBytes(input.SourceFile)));
            string[] dependencies = definition.GetResourceIds().ToArray();
            return new(input.Id, input.Group, Type, FormatVersion, Encoding.UTF8.GetBytes(definition.ToJson()), input.Properties, Dependencies: dependencies);
        }
    }
}
