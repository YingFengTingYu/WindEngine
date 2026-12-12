using System.Text;
using WindEngine.Fonts;

namespace WindEngine.Resources.Loaders
{
    public sealed class FontStyleLoader : IResourceLoader<FontStyle>
    {
        public string Type => "wind.fontstyle";
        public int FormatVersion => 1;
        public ResourcePayloadUsage PayloadUsage => ResourcePayloadUsage.Transient;

        public FontStyle Load(ResourceLoadContext context, ResourcePayload payload)
        {
            FontStyleDefinition definition = FontStyleDefinition.Parse(new UTF8Encoding(false, true).GetString(payload.Bytes.Span));
            Dictionary<string, FontAsset> fonts = new(StringComparer.Ordinal);
            foreach (string resource in definition.GetResourceIds())
            {
                ResourceId id = context.Resolve(resource);
                fonts.Add(resource, context.Require<FontAsset>(id));
            }

            return new FontStyle(definition, fonts);
        }
    }
}
