using WindEngine.Resources;

namespace WindEngine;

internal static class EditorMenuTranslations
{
    internal const string ResourcePrefix = "EngineStrings.";
    internal static ResourceId ResourceIdFor(string language) => new("engine", ResourcePrefix + language);
    internal static readonly string[] Keys = ["ui.edit.select_all", "ui.edit.cut", "ui.edit.copy", "ui.edit.paste"];

    // Only used if an older engine catalog was deployed without the UI bundle.
    private static readonly string[] LegacyEnglish = ["Select all", "Cut", "Copy", "Paste"];
    internal static string LegacyFallback(int index) => LegacyEnglish[index];
}
