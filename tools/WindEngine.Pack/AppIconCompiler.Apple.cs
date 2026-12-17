using StbImageSharp;

namespace WindEngine.Build;

internal static partial class AppIconCompiler
{
    private static readonly object CatalogInfo = new { author = "windengine", version = 1 };
    private static readonly (int Size, int Scale)[] LegacyIconSizes =
        [(57, 1), (57, 2), (60, 2), (60, 3), (72, 1), (72, 2), (76, 1), (76, 2), (83, 2)];

    private static string LegacyIconFilename(string name, int size, int scale)
        => $"{name}_{size}{(scale == 1 ? "" : $"@{scale}x")}.png";

    private static void WriteComposerIcon(IconOutput files, string name, ImageResult background, ImageResult foreground,
        ImageResult darkBackground, ImageResult darkForeground, ImageResult monochrome)
    {
        string bundle = name + ".icon";
        var groups = new List<object>();
        if (foreground == null)
        {
            groups.Add(new { layers = new[] { WriteLayer("Icon", background, darkBackground, monochrome) } });
        }
        else
        {
            // Icon Composer lists the topmost group first.
            groups.Add(new { layers = new[] { WriteLayer("Foreground", foreground, darkForeground, monochrome) } });
            var backgroundLayer = WriteLayer("Background", background, darkBackground, mono: null, opaque: true);
            if (monochrome != null)
                backgroundLayer["hidden-specializations"] = new[] { new { appearance = "tinted", value = true } };
            groups.Add(new { layers = new[] { backgroundLayer } });
        }
        files.Json($"{bundle}/icon.json", new { groups });

        Dictionary<string, object> WriteLayer(string layerName, ImageResult image, ImageResult dark, ImageResult mono,
            bool opaque = false)
        {
            string filename = layerName + ".png";
            files.Png($"{bundle}/Assets/{filename}", image, 1024, opaque);
            var layer = new Dictionary<string, object> { ["name"] = layerName };
            if (dark == null && mono == null)
            {
                layer["image-name"] = filename;
                return layer;
            }

            // Xcode prefers a standalone image-name over the entire specialization list.
            var variants = new List<object> { new { value = filename } };
            AddVariant(dark, "dark", layerName + "Dark.png", opaque);
            AddVariant(mono, "tinted", "Monochrome.png", opaque: false);
            layer["image-name-specializations"] = variants;
            return layer;

            void AddVariant(ImageResult variant, string appearance, string variantFile, bool opaque)
            {
                if (variant == null) return;
                files.Png($"{bundle}/Assets/{variantFile}", variant, 1024, opaque);
                variants.Add(new { appearance, value = variantFile });
            }
        }
    }

    private static void WriteAppleIconSet(IconOutput files, ImageResult image, string name, bool catalyst)
    {
        const string catalog = "AppIcons.xcassets";
        string set = $"{catalog}/{name}.appiconset";
        files.Json($"{catalog}/Contents.json", new { info = CatalogInfo });
        var images = new List<object>();
        void Add(string idiom, string size, int scale, int pixels)
        {
            string filename = $"icon-{idiom}-{size}@{scale}x.png";
            files.Png($"{set}/{filename}", image, pixels, opaque: idiom != "mac");
            images.Add(new { idiom, filename, size = $"{size}x{size}", scale = $"{scale}x" });
        }

        foreach (int size in new[] { 20, 29, 40, 60 })
            foreach (int scale in new[] { 2, 3 })
                Add("iphone", size.ToString(), scale, size * scale);
        foreach (int size in new[] { 20, 29, 40, 76 })
            foreach (int scale in new[] { 1, 2 })
                Add("ipad", size.ToString(), scale, size * scale);
        Add("ipad", "83.5", 2, 167);
        Add("ios-marketing", "1024", 1, 1024);
        if (catalyst)
            foreach (int size in new[] { 16, 32, 128, 256, 512 })
                foreach (int scale in new[] { 1, 2 })
                    Add("mac", size.ToString(), scale, size * scale);
        files.Json($"{set}/Contents.json", new { images, info = CatalogInfo });
    }

    private static void WriteVisionIconSet(IconOutput files, ImageResult background, ImageResult foreground, string name)
    {
        const string catalog = "AppIcons.xcassets";
        string stack = $"{catalog}/{name}.solidimagestack";
        files.Json($"{catalog}/Contents.json", new { info = CatalogInfo });
        var layers = new[] { "Front", "Back" };
        files.Json($"{stack}/Contents.json", new
        {
            layers = layers.Select(layer => new { filename = layer + ".solidimagestacklayer" }),
            info = CatalogInfo,
        });
        foreach (string layer in layers)
        {
            string directory = $"{stack}/{layer}.solidimagestacklayer";
            files.Json($"{directory}/Contents.json", new { info = CatalogInfo });
            string set = $"{directory}/Content.imageset";
            files.Png($"{set}/icon.png", layer == "Back" ? background : foreground ?? Transparent, 1024, opaque: layer == "Back");
            files.Json($"{set}/Contents.json", new
            {
                images = new[] { new { filename = "icon.png", idiom = "vision", scale = "1x" } },
                info = CatalogInfo,
            });
        }
    }

    private static void WriteTvIconSet(IconOutput files, ImageResult flat, ImageResult background, ImageResult foreground, string name)
    {
        const string catalog = "AppIcons.xcassets";
        string brand = $"{catalog}/{name}.brandassets";
        const string small = "App Icon.imagestack";
        const string large = "App Icon - App Store.imagestack";
        const string shelf = "Top Shelf Image Wide.imageset";
        files.Json($"{catalog}/Contents.json", new { info = CatalogInfo });
        files.Json($"{brand}/Contents.json", new
        {
            assets = new[]
            {
                new { idiom = "tv", filename = large, role = "primary-app-icon", size = "1280x768" },
                new { idiom = "tv", filename = small, role = "primary-app-icon", size = "400x240" },
                new { idiom = "tv", filename = shelf, role = "top-shelf-image-wide", size = "2320x720" },
            },
            info = CatalogInfo,
        });
        WriteStack(small, 400, 240, 2);
        WriteStack(large, 1280, 768, 1);
        WriteImageSet($"{brand}/{shelf}", flat, 2320, 720, 2, opaque: true);

        void WriteStack(string stackName, int width, int height, int scales)
        {
            string stack = $"{brand}/{stackName}";
            const string frontLayer = "Foreground.imagestacklayer";
            const string backLayer = "Background.imagestacklayer";
            files.Json($"{stack}/Contents.json", new
            {
                layers = new[] { new { filename = frontLayer }, new { filename = backLayer } },
                info = CatalogInfo,
            });
            WriteLayer(frontLayer, foreground ?? Transparent, opaque: false);
            WriteLayer(backLayer, background, opaque: true);

            void WriteLayer(string layerName, ImageResult image, bool opaque)
            {
                string layer = $"{stack}/{layerName}";
                files.Json($"{layer}/Contents.json", new { info = CatalogInfo });
                WriteImageSet($"{layer}/Content.imageset", image, width, height, scales, opaque);
            }
        }

        void WriteImageSet(string set, ImageResult image, int width, int height, int scales, bool opaque)
        {
            var images = Enumerable.Range(1, scales).Select(scale =>
            {
                string filename = $"icon@{scale}x.png";
                files.RectPng($"{set}/{filename}", image, width * scale, height * scale, opaque, transparentOutside: !opaque);
                return new { idiom = "tv", filename, scale = $"{scale}x" };
            }).ToArray();
            files.Json($"{set}/Contents.json", new { images, info = CatalogInfo });
        }
    }
}
