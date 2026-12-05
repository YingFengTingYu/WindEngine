using Bootsharp;
using WindEngine.Samples.UiGallery;

public static partial class GalleryExports
{
    internal static GalleryApp App { get; set; }

    [Export]
    public static void SelectDemo(string id) => App?.RequestDemo(id);

    [Import]
    public static partial void Report(string control, string value);

    [Import]
    public static partial void Ready(string id);
}
