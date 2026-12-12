using WindEngine.Fonts;

namespace WindEngine.Resources
{
    public sealed class FontStyle
    {
        internal FontStyleDefinition Definition { get; }
        internal IReadOnlyDictionary<string, FontAsset> Fonts { get; }

        internal FontStyle(FontStyleDefinition definition, IReadOnlyDictionary<string, FontAsset> fonts)
        {
            Definition = definition;
            Fonts = fonts;
        }
    }
}
