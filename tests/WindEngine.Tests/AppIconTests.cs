using System.Buffers.Binary;
using System.Text.Json;
using System.Xml.Linq;
using StbImageSharp;
using StbImageWriteSharp;
using WindEngine.Build;

internal static class AppIconTests
{
    internal static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("wind-app-icons-");
        try
        {
            string background = Path.Combine(directory.FullName, "background.png");
            string foreground = Path.Combine(directory.FullName, "foreground.png");
            WriteMaster(background, [0, 0, 255, 255]);
            WriteMaster(foreground, [255, 0, 0, 128]);
            const string name = "app_icon";
            string[] platforms = ["windows", "uwp", "linux", "android", "macos", "ios", "ios-legacy", "maccatalyst",
                "tvos", "openharmony", "switch", "web", "png"];
            foreach (string platform in platforms)
            {
                string output = Path.Combine(directory.FullName, platform);
                string list = Path.Combine(directory.FullName, platform + ".list");
                AppIconCompiler.Compile(null, output, platform, name, background, foreground, list);
                if (File.ReadAllLines(list).Length != Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length)
                    throw new Exception($"The {platform} output inventory is incomplete.");
            }

            string FileAt(string relativePath) => Path.Combine(directory.FullName, relativePath);
            byte[] ico = File.ReadAllBytes(FileAt("windows/app_icon.ico"));
            int icoOffset = BinaryPrimitives.ReadInt32LittleEndian(ico.AsSpan(18));
            CheckPixel(ico[icoOffset..], 16, 16, [128, 0, 127, 255]);
            foreach (string platform in new[] { "ios", "macos", "maccatalyst" })
            {
                string bundle = $"{platform}/{name}.icon";
                using var composer = JsonDocument.Parse(File.ReadAllText(FileAt($"{bundle}/icon.json")));
                var groups = composer.RootElement.GetProperty("groups");
                if (groups.GetArrayLength() != 2 ||
                    groups[0].GetProperty("layers")[0].GetProperty("image-name").GetString() != "Foreground.png" ||
                    groups[1].GetProperty("layers")[0].GetProperty("image-name").GetString() != "Background.png")
                    throw new Exception($"Expected separate background and foreground groups in the {platform} Icon Composer bundle.");
                CheckPixel(File.ReadAllBytes(FileAt($"{bundle}/Assets/Background.png")), 1024, 1024, [0, 0, 255, 255]);
                CheckPixel(File.ReadAllBytes(FileAt($"{bundle}/Assets/Foreground.png")), 1024, 1024, [255, 0, 0, 128]);
            }

            AppIconCompiler.Compile(null, FileAt("flat-mac"), "macos", name, background, foreground, flatApple: true);
            byte[] icns = File.ReadAllBytes(FileAt("flat-mac/app_icon.icns"));
            if (!icns.AsSpan().StartsWith("icns"u8))
                throw new Exception("Missing ICNS header.");
            CheckPixel(icns[16..], 16, 16, [128, 0, 127, 255]);
            CheckPixel(File.ReadAllBytes(FileAt("uwp/Assets/Square44x44Logo.png")), 44, 44, [128, 0, 127, 255]);
            CheckPixel(File.ReadAllBytes(FileAt("web/icon-32.png")), 32, 32, [128, 0, 127, 255]);
            CheckPixel(File.ReadAllBytes(FileAt("linux/share/icons/hicolor/48x48/apps/app_icon.png")), 48, 48, [128, 0, 127, 255]);
            CheckPixel(File.ReadAllBytes(FileAt("ios-legacy/app_icon_83@2x.png")), 167, 167, [128, 0, 127, 255]);
            AppIconCompiler.Compile(null, FileAt("flat-ios"), "ios", name, background, foreground, flatApple: true);
            byte[] applePng = File.ReadAllBytes(FileAt("flat-ios/AppIcons.xcassets/app_icon.appiconset/icon-ios-marketing-1024@1x.png"));
            CheckPixel(applePng, 1024, 1024, [128, 0, 127, 255]);
            if (applePng[25] != 2)
                throw new Exception("The iOS App Store icon should be RGB PNG.");

            XNamespace android = "http://schemas.android.com/apk/res/android";
            var drawable = XDocument.Load(FileAt("android/mipmap-anydpi-v26/app_icon.xml")).Root;
            if ((string)drawable.Element("foreground").Attribute(android + "drawable") != "@mipmap/app_icon_foreground")
                throw new Exception("The Android adaptive icon is missing the foreground resource reference.");
            CheckPixel(File.ReadAllBytes(FileAt("android/mipmap-mdpi/app_icon.png")), 48, 48, [128, 0, 127, 255]);
            CheckPixel(File.ReadAllBytes(FileAt("android/mipmap-mdpi/app_icon_foreground.png")), 108, 108, [255, 0, 0, 128]);
            CheckPixel(File.ReadAllBytes(FileAt("android/mipmap-mdpi/app_icon_background.png")), 108, 108, [0, 0, 255, 255]);

            using var harmony = JsonDocument.Parse(File.ReadAllText(FileAt("openharmony/app_icon_layers.json")));
            if (harmony.RootElement.GetProperty("layered-image").GetProperty("background").GetString() != "$media:app_icon_background")
                throw new Exception("The OpenHarmony layered icon is missing its background resource reference.");
            const string stack = "tvos/AppIcons.xcassets/app_icon.brandassets/App Icon.imagestack";
            using var tv = JsonDocument.Parse(File.ReadAllText(FileAt(stack + "/Contents.json")));
            if (tv.RootElement.GetProperty("layers")[0].GetProperty("filename").GetString() != "Foreground.imagestacklayer")
                throw new Exception("The tvOS foreground layer must be above the background.");
            CheckPixel(File.ReadAllBytes(FileAt(stack + "/Foreground.imagestacklayer/Content.imageset/icon@1x.png")),
                400, 240, [0, 0, 0, 0]);
            CheckPixel(File.ReadAllBytes(FileAt(stack + "/Background.imagestacklayer/Content.imageset/icon@1x.png")),
                400, 240, [0, 0, 255, 255]);
            CheckPixel(File.ReadAllBytes(FileAt("png/app_icon.png")), 1024, 1024, [128, 0, 127, 255]);

            byte[] jpeg = File.ReadAllBytes(FileAt("switch/app_icon.jpg"));
            if (!jpeg.AsSpan().StartsWith(new byte[] { 0xff, 0xd8 }))
                throw new Exception("The Switch icon must be a JPEG.");
            CheckPixel(jpeg, 256, 256, [128, 0, 127, 255], tolerance: 3);

            AppIconCompiler.Compile(background, FileAt("single"), "android", name);
            drawable = XDocument.Load(FileAt("single/mipmap-anydpi-v26/app_icon.xml")).Root;
            if ((string)drawable.Element("foreground").Attribute(android + "drawable") != "@android:color/transparent")
                throw new Exception("A single image should also produce a valid Android adaptive icon.");
            CheckPixel(File.ReadAllBytes(FileAt("single/mipmap-mdpi/app_icon.png")), 48, 48, [0, 0, 255, 255]);
        }
        finally { directory.Delete(recursive: true); }
    }

    private static void WriteMaster(string path, byte[] color)
    {
        const int size = 1024;
        var pixels = new byte[size * size * 4];
        for (int i = 0; i < pixels.Length; i += 4)
            color.CopyTo(pixels, i);
        using var file = File.Create(path);
        new ImageWriter().WritePng(pixels, size, size, StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha, file);
    }

    private static void CheckPixel(byte[] data, int width, int height, byte[] color, int tolerance = 0)
    {
        using var stream = new MemoryStream(data);
        var image = ImageResult.FromStream(stream, StbImageSharp.ColorComponents.RedGreenBlueAlpha);
        if (image.Width != width || image.Height != height ||
            color.Where((value, channel) => Math.Abs(value - image.Data[channel]) > tolerance).Any())
            throw new Exception($"Expected a {width}x{height} icon with the specified RGBA values.");
    }
}
