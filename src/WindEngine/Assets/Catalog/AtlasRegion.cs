using System.Globalization;
using WindEngine.Resources;

namespace WindEngine.Assets.Catalog;

internal readonly record struct AtlasRegion(string Parent, int X, int Y, int Width, int Height)
{
    internal Dictionary<string, string> ToProperties() => new()
    {
        ["atlas"] = Parent,
        ["x"] = X.ToString(CultureInfo.InvariantCulture),
        ["y"] = Y.ToString(CultureInfo.InvariantCulture),
        ["width"] = Width.ToString(CultureInfo.InvariantCulture),
        ["height"] = Height.ToString(CultureInfo.InvariantCulture)
    };

    internal static bool TryRead(ResourceDescriptor descriptor, out AtlasRegion region)
    {
        var properties = descriptor.Properties;
        region = default;
        if (!properties.TryGetValue("atlas", out var parent)) return false;
        int Number(string key) => properties.TryGetValue(key, out var text) &&
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                ? value : throw new InvalidDataException($"Invalid atlas {key} for {descriptor.Id}.");
        region = new(parent, Number("x"), Number("y"), Number("width"), Number("height"));
        return true;
    }
}
