using Bootsharp;
using WindEngine.Samples.UiGallery;

public static partial class GalleryBrowser
{
    internal static GalleryApp App { get; set; }

    [Export]
    public static void AddressChanged(string id) => App?.RequestDemo(id);

    [Import]
    public static partial string ReadDemoId();

    [Import]
    public static partial void WriteDemoId(string id);
}
