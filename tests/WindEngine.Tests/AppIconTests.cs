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
                "tvos", "openharmony", "switch", "web", "png", "vita", "visionos", "tizen", "wp7",
                "freebsd", "netbsd", "openbsd", "haiku"];
            foreach (string platform in platforms)
            {
                string output = Path.Combine(directory.FullName, platform);
                string list = Path.Combine(directory.FullName, platform + ".list");
                AppIconCompiler.Compile(null, output, platform, name, background, foreground, list);
                if (File.ReadAllLines(list).Length != Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length)
                    throw new Exception($"The {platform} output inventory is incomplete.");
            }

            string FileAt(string relativePath) => Path.Combine(directory.FullName, relativePath);
            foreach (string desktop in new[] { "freebsd", "netbsd", "openbsd" })
                CheckPixel(File.ReadAllBytes(FileAt($"{desktop}/share/icons/hicolor/128x128/apps/app_icon.png")), 128, 128, [128, 0, 127, 255]);
            CheckPixel(File.ReadAllBytes(FileAt("wp7/Icon.png")), 62, 62, [128, 0, 127, 255]);
            CheckPixel(File.ReadAllBytes(FileAt("wp7/Background.png")), 173, 173, [128, 0, 127, 255]);
            CheckPixel(File.ReadAllBytes(FileAt("tizen/shared/res/app_icon.png")), 117, 117, [128, 0, 127, 255]);
            var vita = File.ReadAllBytes(FileAt("vita/app_icon.png"));
            if (vita[25] != 3 || BinaryPrimitives.ReadInt32BigEndian(vita.AsSpan(16)) != 128 ||
                BinaryPrimitives.ReadInt32BigEndian(vita.AsSpan(20)) != 128) throw new Exception("Expected 128x128 indexed Vita artwork.");
            foreach (int side in new[] { 16, 32 })
                if (new FileInfo(FileAt($"haiku/haiku/icon-{side}.rgba")).Length != side * side * 4)
                    throw new Exception("Invalid Haiku bitmap size.");
            string visionStack = "visionos/AppIcons.xcassets/app_icon.solidimagestack";
            CheckPixel(File.ReadAllBytes(FileAt($"{visionStack}/Front.solidimagestacklayer/Content.imageset/icon.png")), 1024, 1024, [255, 0, 0, 128]);
            CheckPixel(File.ReadAllBytes(FileAt($"{visionStack}/Back.solidimagestacklayer/Content.imageset/icon.png")), 1024, 1024, [0, 0, 255, 255]);
            foreach (string layer in new[] { "Front", "Back" })
            {
                string path = FileAt($"{visionStack}/{layer}.solidimagestacklayer/Content.imageset/Contents.json");
                using var catalog = JsonDocument.Parse(File.ReadAllBytes(path));
                if (catalog.RootElement.GetProperty("images")[0].GetProperty("scale").GetString() != "2x")
                    throw new Exception("A 1024px visionOS layer must fill a 512pt icon stack at 2x.");
            }
            string small = FileAt("windows/app_icon.png");
            try
            {
                AppIconCompiler.Compile(small, FileAt("small"), "png", name);
                throw new Exception("A small master requires explicit opt-in.");
            }
            catch (InvalidDataException) { }
            AppIconCompiler.Compile(small, FileAt("small"), "png", name, allowUpscale: true);
            CheckPixel(File.ReadAllBytes(FileAt("small/app_icon.png")), 1024, 1024, [128, 0, 127, 255]);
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
            foreach (string sdl in new[] { "windows", "flat-mac" })
                CheckPixel(File.ReadAllBytes(FileAt($"{sdl}/app_icon.png")), 128, 128, [128, 0, 127, 255]);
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

            CheckAppearances(directory.FullName, background, foreground, name);

            AppIconCompiler.Compile(background, FileAt("single"), "android", name);
            drawable = XDocument.Load(FileAt("single/mipmap-anydpi-v26/app_icon.xml")).Root;
            if ((string)drawable.Element("foreground").Attribute(android + "drawable") != "@android:color/transparent")
                throw new Exception("A single image should also produce a valid Android adaptive icon.");
            CheckPixel(File.ReadAllBytes(FileAt("single/mipmap-mdpi/app_icon.png")), 48, 48, [0, 0, 255, 255]);
        }
        finally { directory.Delete(recursive: true); }
    }

    private static void CheckAppearances(string directory, string background, string foreground, string name)
    {
        string night = Path.Combine(directory, "night.png");
        string mono = Path.Combine(directory, "mono.png");
        WriteMaster(night, [8, 15, 42, 255]);
        WriteMaster(mono, [255, 255, 255, 128]);

        string layered = Path.Combine(directory, "layered-appearances");
        AppIconCompiler.Compile(null, layered, "macos", name, background, foreground,
            appearances: new(DarkBackground: night, Monochrome: mono));
        string layeredBundle = Path.Combine(layered, name + ".icon");
        using var layeredIcon = JsonDocument.Parse(File.ReadAllText(Path.Combine(layeredBundle, "icon.json")));
        var groups = layeredIcon.RootElement.GetProperty("groups");
        var foregroundLayer = groups[0].GetProperty("layers")[0];
        var backgroundLayer = groups[1].GetProperty("layers")[0];
        CheckVariants(foregroundLayer, (null, "Foreground.png"), ("tinted", "Monochrome.png"));
        CheckVariants(backgroundLayer, (null, "Background.png"), ("dark", "BackgroundDark.png"));
        var hidden = backgroundLayer.GetProperty("hidden-specializations")[0];
        if (hidden.GetProperty("appearance").GetString() != "tinted" || !hidden.GetProperty("value").GetBoolean())
            throw new Exception("The monochrome silhouette must have no colored background.");
        CheckPixel(File.ReadAllBytes(Path.Combine(layeredBundle, "Assets", "Foreground.png")), 1024, 1024, [255, 0, 0, 128]);
        CheckPixel(File.ReadAllBytes(Path.Combine(layeredBundle, "Assets", "BackgroundDark.png")), 1024, 1024, [8, 15, 42, 255]);

        string single = Path.Combine(directory, "single-appearances");
        AppIconCompiler.Compile(background, single, "ios", name, appearances: new(DarkSource: night, Monochrome: mono));
        string singleBundle = Path.Combine(single, name + ".icon");
        using var singleIcon = JsonDocument.Parse(File.ReadAllText(Path.Combine(singleBundle, "icon.json")));
        var singleGroups = singleIcon.RootElement.GetProperty("groups");
        if (singleGroups.GetArrayLength() != 1)
            throw new Exception("Single images should use one Icon Composer layer.");
        CheckVariants(singleGroups[0].GetProperty("layers")[0], (null, "Icon.png"), ("dark", "IconDark.png"),
            ("tinted", "Monochrome.png"));
        CheckPixel(File.ReadAllBytes(Path.Combine(singleBundle, "Assets", "IconDark.png")), 1024, 1024, [8, 15, 42, 255]);
        CheckPixel(File.ReadAllBytes(Path.Combine(singleBundle, "Assets", "Monochrome.png")), 1024, 1024, [255, 255, 255, 128]);

        string android = Path.Combine(directory, "android-monochrome");
        AppIconCompiler.Compile(background, android, "android", name, appearances: new(Monochrome: mono));
        XNamespace ns = "http://schemas.android.com/apk/res/android";
        var v26 = XDocument.Load(Path.Combine(android, "mipmap-anydpi-v26", name + ".xml")).Root;
        var v33 = XDocument.Load(Path.Combine(android, "mipmap-anydpi-v33", name + ".xml")).Root;
        if (v26.Element("monochrome") != null ||
            (string)v33.Element("monochrome").Attribute(ns + "drawable") != $"@mipmap/{name}_monochrome")
            throw new Exception("Only the Android 13 adaptive icon should use the monochrome resource.");
        CheckPixel(File.ReadAllBytes(Path.Combine(android, "mipmap-mdpi", name + "_monochrome.png")), 108, 108, [255, 255, 255, 128]);

        static void CheckVariants(JsonElement layer, params (string Appearance, string Filename)[] expected)
        {
            var variants = layer.GetProperty("image-name-specializations").EnumerateArray()
                .Select(item => (item.TryGetProperty("appearance", out var appearance) ? appearance.GetString() : null,
                    item.GetProperty("value").GetString()));
            if (layer.TryGetProperty("image-name", out _) || !variants.SequenceEqual(expected))
                throw new Exception("Unexpected Icon Composer appearance overrides.");
        }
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
