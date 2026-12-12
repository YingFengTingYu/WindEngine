using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Globalization;
using WindEngine.Resources;

namespace WindEngine.Assets;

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

    internal Image CreateImage(ResourceLoadContext context, IGraphicsDriver driver)
    {
        var image = context.Require<Image>(context.Resolve(Parent));
        if (X < 0 || Y < 0 || Width < 1 || Height < 1 || X > image.Width - Width || Y > image.Height - Height)
            throw new InvalidDataException($"Atlas region is outside its parent: {context.Descriptor.Id}");
        return driver.CreateImage(image, X, Y, Width, Height);
    }
}
