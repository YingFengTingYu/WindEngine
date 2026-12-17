using System.Reflection;

namespace WindEngine.App;

internal static class DesktopAppIcon
{
    // WindEngine.Build embeds this image in the executable for both loose and single-file games.
    internal static void Apply(Action<ReadOnlyMemory<byte>, int, int> setIcon)
    {
        using Stream icon = Assembly.GetEntryAssembly()?.GetManifestResourceStream("WindEngine.AppIcon.png");
        if (icon == null) return;
        using var bytes = new MemoryStream();
        icon.CopyTo(bytes);
        setIcon(bytes.ToArray(), 128, 128);
    }
}
