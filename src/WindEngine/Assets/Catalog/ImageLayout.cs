using System.Globalization;
using WindEngine.Graphics.Imaging;

namespace WindEngine.Assets.Catalog;

// The region selects physical texels. Layout describes the logical image inside that region.
internal readonly record struct ImageLayout(int? LogicalWidth, int? LogicalHeight, int Cols = 1, int Rows = 1,
    int OffsetX = 0, int OffsetY = 0, ImageAnimationDefinition? AnimInfo = null)
{
    internal static bool IsField(string key) => key is "logicalWidth" or "logicalHeight" or "cols" or "rows" or "offsetX" or "offsetY";

    internal static ImageLayout Read(string id, IReadOnlyDictionary<string, string> properties) =>
        Read(id, properties, out _);

    internal static ImageLayout Read(string id, IReadOnlyDictionary<string, string> properties, out AnimInfo? animation)
    {
        int? Number(string key)
        {
            if (properties == null || !properties.TryGetValue(key, out string value)) return null;
            if (int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number)) return number;
            throw new InvalidDataException($"Invalid image property {key} for {id}.");
        }
        if (properties?.ContainsKey("invScale") == true)
            throw new InvalidDataException($"Use logicalWidth and logicalHeight for {id}.");
        var layout = new ImageLayout(Number("logicalWidth"), Number("logicalHeight"),
            Number("cols") ?? 1, Number("rows") ?? 1, Number("offsetX") ?? 0, Number("offsetY") ?? 0,
            properties != null && properties.TryGetValue("animInfo", out string json) ? ImageAnimationDefinition.Parse(id, json) : null);
        animation = layout.Validate(id);
        return layout;
    }

    internal AnimInfo? Validate(string id)
    {
        if (LogicalWidth.HasValue != LogicalHeight.HasValue || LogicalWidth is < 1 || LogicalHeight is < 1 ||
            Cols < 1 || Rows < 1 || (long)Cols * Rows > int.MaxValue || Cols > LogicalWidth || Rows > LogicalHeight)
            throw new InvalidDataException($"Invalid logical size or frame grid for {id}.");
        return AnimInfo?.Create(id, Cols * Rows);
    }

    internal void Write(Dictionary<string, string> properties)
    {
        void Put(string key, int n) => properties[key] = n.ToString(CultureInfo.InvariantCulture);
        if (LogicalWidth is int w && LogicalHeight is int h)
        {
            Put("logicalWidth", w);
            Put("logicalHeight", h);
        }
        if (Cols != 1) Put("cols", Cols);
        if (Rows != 1) Put("rows", Rows);
        if (OffsetX != 0) Put("offsetX", OffsetX);
        if (OffsetY != 0) Put("offsetY", OffsetY);
        if (AnimInfo != null) properties["animInfo"] = AnimInfo.ToJson();
    }

    internal Image Apply(Image image, AnimInfo? animation)
    {
        if (LogicalWidth is int w && LogicalHeight is int h) image.SetLogicalSize(w, h);
        image.NumCols = Cols;
        image.NumRows = Rows;
        image.Offset = new(OffsetX, OffsetY);
        image.AnimInfo = animation;
        return image;
    }
}
