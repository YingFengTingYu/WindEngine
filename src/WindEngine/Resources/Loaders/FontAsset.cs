using WindEngine.Fonts.OpenType;

namespace WindEngine.Resources
{
    public readonly record struct FontVariationAxis(string Tag, float Minimum, float Default, float Maximum);

    /// <summary>Font data owned by a resource lease, with a selected TTC face.</summary>
    public sealed class FontAsset
    {
        public ReadOnlyMemory<byte> Bytes { get; }
        public int FaceIndex { get; }
        /// <summary>Number of CPAL palettes in the selected face, including its default palette.</summary>
        public int GetColorPaletteCount()
        {
            var tables = new OpenTypeTables(Bytes, SfntDirectory.ValidateFont(Bytes.Span, FaceIndex));
            var cpal = tables["CPAL"];
            return cpal.Empty ? 0 : cpal.U16(4);
        }

        public IReadOnlyList<FontVariationAxis> GetVariationAxes()
        {
            var tables = new OpenTypeTables(Bytes, SfntDirectory.ValidateFont(Bytes.Span, FaceIndex));
            var fvar = tables["fvar"];
            if (fvar.Empty) return [];
            var axes = new FontVariationAxis[fvar.U16(8)];
            for (int i = 0; i < axes.Length; i++)
            {
                int at = fvar.U16(4) + i * fvar.U16(10);
                float Coordinate(int offset) => unchecked((int)fvar.Tag(at + offset)) / 65536f;
                axes[i] = new(System.Text.Encoding.ASCII.GetString(fvar.Bytes.Span.Slice(at, 4)), Coordinate(4), Coordinate(8), Coordinate(12));
            }
            return axes;
        }

        public FontAsset(ReadOnlyMemory<byte> bytes, int faceIndex = 0)
        {
            SfntDirectory.ValidateFont(bytes.Span, faceIndex);
            Bytes = bytes;
            FaceIndex = faceIndex;
        }
    }

    public sealed class FontAssetLoader : IResourceLoader<FontAsset>
    {
        public string Type => "wind.font";
        public int FormatVersion => 1;

        public FontAsset Load(ResourceLoadContext context, ResourcePayload payload)
        {
            int faceIndex = int.Parse(context.Descriptor.Properties.GetValueOrDefault("face_index") ?? "0", System.Globalization.CultureInfo.InvariantCulture);
            return new FontAsset(payload.Bytes, faceIndex);
        }

        public void Unload(FontAsset asset)
        {
        }
    }
}
