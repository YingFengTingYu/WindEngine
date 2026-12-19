using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using StbImageSharp;
using StbImageWriteSharp;

namespace WindEngine.Build
{
    internal static partial class AppIconCompiler
    {
        internal sealed record Appearances(string DarkSource = null, string DarkBackground = null,
            string DarkForeground = null, string Monochrome = null);

        internal static void Compile(string sourcePath, string output, string platform, string name,
            string backgroundPath = null, string foregroundPath = null, string fileListPath = null, bool flatApple = false,
            Appearances appearances = null, bool allowUpscale = false)
        {
            ArgumentException.ThrowIfNullOrEmpty(name);
            if (name.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_'))
            {
                throw new ArgumentException("App icon names must use ASCII letters, digits or underscores.", nameof(name));
            }

            bool layered = !string.IsNullOrEmpty(backgroundPath) || !string.IsNullOrEmpty(foregroundPath);
            if (layered ? !string.IsNullOrEmpty(sourcePath) || string.IsNullOrEmpty(backgroundPath) || string.IsNullOrEmpty(foregroundPath)
                : string.IsNullOrEmpty(sourcePath))
            {
                throw new ArgumentException("Supply a single icon source or both a background and a foreground.");
            }

            appearances ??= new();
            if (layered && appearances.DarkSource != null ||
                !layered && (appearances.DarkBackground != null || appearances.DarkForeground != null))
            {
                throw new ArgumentException("Dark icon inputs must use the same single-image or layered format as the default icon.");
            }

            var background = Load(layered ? backgroundPath : sourcePath, allowUpscale && !layered);
            var foreground = layered ? Load(foregroundPath) : null;
            var darkBackground = LoadOptional(layered ? appearances.DarkBackground : appearances.DarkSource);
            var darkForeground = LoadOptional(appearances.DarkForeground);
            var monochrome = LoadOptional(appearances.Monochrome);
            platform = platform.ToLowerInvariant();
            var files = new IconOutput(output);
            if (!flatApple && platform is ("macos" or "ios" or "maccatalyst") &&
                (layered || darkBackground != null || monochrome != null))
            {
                WriteComposerIcon(files, name, background, foreground, darkBackground, darkForeground, monochrome);
                if (fileListPath != null) files.SaveList(fileListPath);
                return;
            }

            var flat = layered ? Composite(background, foreground) : background;
            switch (platform)
            {
                case "png":
                    files.Png(name + ".png", flat, 1024);
                    break;
                case "windows":
                    files.Png(name + ".png", flat, 128);
                    files.Write(name + ".ico", path => WriteIco(path, flat));
                    break;
                case "macos":
                    files.Png(name + ".png", flat, 128);
                    files.Write(name + ".icns", path => WriteIcns(path, flat));
                    files.Text("AppIcon.plist", $"""<?xml version="1.0" encoding="UTF-8"?><plist version="1.0"><dict><key>CFBundleIconFile</key><string>{name}.icns</string></dict></plist>""");
                    break;
                case "ios":
                case "maccatalyst":
                    WriteAppleIconSet(files, flat, name, platform == "maccatalyst");
                    break;
                case "ios-legacy":
                    foreach (var (size, scale) in LegacyIconSizes)
                        files.Png(LegacyIconFilename(name, size, scale), flat, size == 83 ? 167 : size * scale, opaque: true);
                    break;
                case "tvos":
                    WriteTvIconSet(files, flat, background, foreground, name);
                    break;
                case "uwp":
                    foreach (var (file, size) in new[] { ("StoreLogo", 50), ("Square44x44Logo", 44),
                        ("Square70x70Logo", 70), ("Square71x71Logo", 71), ("Square150x150Logo", 150), ("Square310x310Logo", 310) })
                        files.Png("Assets/" + file + ".png", flat, size);
                    files.RectPng("Assets/Wide310x150Logo.png", flat, 310, 150, opaque: false);
                    break;
                case "android":
                    WriteAndroidIcons(files, flat, background, foreground, monochrome, name);
                    break;
                case "openharmony":
                    var foregroundPathName = name + "_foreground.png";
                    files.Png(name + ".png", flat, 512);
                    files.Png(name + "_background.png", background, 512, opaque: true);
                    files.Png(foregroundPathName, foreground ?? Transparent, 512);
                    files.Text(name + "_layers.json", $$"""
                        {
                          "layered-image": {
                            "background": "$media:{{name}}_background",
                            "foreground": "$media:{{name}}_foreground"
                          }
                        }
                        """);
                    break;
                case "tizen":
                    files.Png($"shared/res/{name}.png", flat, 117);
                    break;
                case "visionos":
                    WriteVisionIconSet(files, background, foreground, name);
                    break;
                case "wp7":
                    files.Png("Icon.png", flat, 62);
                    files.Png("Background.png", flat, 173);
                    break;
                case "haiku":
                    foreach (int size in new[] { 16, 32 })
                        files.Write($"haiku/icon-{size}.rgba", path => File.WriteAllBytes(path, ResizePixels(flat, size, size)));
                    break;
                case "ps4":
                    files.Png(name + ".png", flat, 512, opaque: true);
                    break;
                case "vita":
                    files.Write(name + ".png", path => WriteVitaIcon(path, ResizePixels(flat, 128, 128)));
                    break;
                case "switch":
                    files.Write(name + ".jpg", path =>
                    {
                        using var jpeg = File.Create(path);
                        new ImageWriter().WriteJpg(ResizePixels(flat, 256, 256, true), 256, 256,
                            StbImageWriteSharp.ColorComponents.RedGreenBlue, jpeg, 95);
                    });
                    break;
                case "freebsd":
                case "openbsd":
                case "netbsd":
                case "linux":
                    foreach (int size in new[] { 16, 32, 48, 64, 128, 256, 512 })
                        files.Png($"share/icons/hicolor/{size}x{size}/apps/{name}.png", flat, size);
                    break;
                case "web":
                    foreach (int size in new[] { 32, 192, 512 })
                        files.Png($"icon-{size}.png", flat, size);
                    files.Write("icon-maskable-512.png", path => File.Copy(Path.Combine(output, "icon-512.png"), path, overwrite: true));
                    files.Png("apple-touch-icon.png", flat, 180, opaque: true);
                    break;
                default:
                    throw new ArgumentException($"Unknown icon platform: {platform}.", nameof(platform));
            }
            if (fileListPath != null) files.SaveList(fileListPath);
        }

        private static readonly ImageResult Transparent = new() { Width = 1, Height = 1, Data = new byte[4] };

        private static ImageResult LoadOptional(string path) => path == null ? null : Load(path);

        private static ImageResult Load(string path, bool allowUpscale = false)
        {
            using var input = File.OpenRead(path);
            var image = ImageResult.FromStream(input, StbImageSharp.ColorComponents.RedGreenBlueAlpha);
            int minimum = allowUpscale ? 128 : 1024;
            if (image.Width != image.Height || image.Width < minimum)
                throw new InvalidDataException($"The app icon master must be square and at least {minimum} pixels: {path}");
            return image;
        }

        private static ImageResult Composite(ImageResult background, ImageResult foreground)
        {
            int size = background.Width;
            byte[] front = foreground.Width == size ? foreground.Data : ResizePixels(foreground, size, size);
            var result = new byte[background.Data.Length];
            for (int pixel = 0; pixel < result.Length; pixel += 4)
            {
                int alpha = front[pixel + 3];
                int frontWeight = alpha * 255;
                int backWeight = background.Data[pixel + 3] * (255 - alpha);
                int total = frontWeight + backWeight;
                if (total == 0) continue;
                for (int c = 0; c < 3; c++)
                    result[pixel + c] = (byte)((front[pixel + c] * frontWeight
                        + background.Data[pixel + c] * backWeight + total / 2) / total);
                result[pixel + 3] = (byte)((total + 127) / 255);
            }
            return new ImageResult { Width = size, Height = size, Data = result };
        }

        private static void WriteAndroidIcons(IconOutput files, ImageResult flat, ImageResult background, ImageResult foreground,
            ImageResult monochrome, string name)
        {
            if (!char.IsAsciiLetterLower(name[0]) || name.Any(char.IsAsciiLetterUpper))
                throw new ArgumentException("An Android icon name must start with a lowercase letter and be lowercase.", nameof(name));

            foreach (var (size, density) in new[] { (48, "mdpi"), (72, "hdpi"), (96, "xhdpi"), (144, "xxhdpi"), (192, "xxxhdpi") })
            {
                string directory = "mipmap-" + density;
                files.Png($"{directory}/{name}.png", flat, size);
                files.Png($"{directory}/{name}_background.png", background, size * 9 / 4, opaque: true);
                files.Png($"{directory}/{name}_foreground.png", foreground ?? flat, size * 9 / 4);
                if (monochrome != null)
                    files.Png($"{directory}/{name}_monochrome.png", monochrome, size * 9 / 4);
            }

            string foregroundResource = foreground == null ? "@android:color/transparent" : $"@mipmap/{name}_foreground";
            string adaptiveIcon = $$"""
                <?xml version="1.0" encoding="utf-8"?>
                <adaptive-icon xmlns:android="http://schemas.android.com/apk/res/android">
                    <background android:drawable="@mipmap/{{name}}_background" />
                    <foreground android:drawable="{{foregroundResource}}" />
                """;
            files.Text($"mipmap-anydpi-v26/{name}.xml", adaptiveIcon + "\n</adaptive-icon>");
            if (monochrome != null)
            {
                files.Text($"mipmap-anydpi-v33/{name}.xml", adaptiveIcon +
                    $"\n    <monochrome android:drawable=\"@mipmap/{name}_monochrome\" />\n</adaptive-icon>");
            }
        }

        private static byte[] ResizePixels(ImageResult source, int width, int height, bool opaque = false, bool transparentOutside = false)
        {
            // Area sampling in premultiplied alpha keeps transparent edges from bleeding.
            int stride = opaque ? 3 : 4;
            var pixels = new byte[width * height * stride];
            int size = Math.Min(width, height);
            double step = (double)source.Width / size;
            double offsetX = (width - size) * step / 2, offsetY = (height - size) * step / 2;
            double area = step * step;
            Span<double> channels = stackalloc double[4];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                double x0 = x * step - offsetX, y0 = y * step - offsetY;
                double x1 = x0 + step, y1 = y0 + step;
                channels.Clear();
                for (int sy = (int)Math.Floor(y0); sy < y1; sy++)
                {
                    if (transparentOutside && (uint)sy >= source.Height) continue;
                    double weightY = Math.Min(y1, sy + 1) - Math.Max(y0, sy);
                    int line = Math.Clamp(sy, 0, source.Height - 1) * source.Width;
                    for (int sx = (int)Math.Floor(x0); sx < x1; sx++)
                    {
                        if (transparentOutside && (uint)sx >= source.Width) continue;
                        double weight = weightY * (Math.Min(x1, sx + 1) - Math.Max(x0, sx));
                        int index = (line + Math.Clamp(sx, 0, source.Width - 1)) * 4;
                        double alphaWeight = source.Data[index + 3] * weight;
                        for (int c = 0; c < 3; c++) channels[c] += source.Data[index + c] * alphaWeight;
                        channels[3] += alphaWeight;
                    }
                }
                if (channels[3] <= 0) continue;
                int pixel = (y * width + x) * stride;
                double divisor = opaque ? area * 255 : channels[3];
                for (int c = 0; c < 3; c++) pixels[pixel + c] = (byte)Math.Clamp(Math.Round(channels[c] / divisor), 0, 255);
                if (!opaque) pixels[pixel + 3] = (byte)Math.Clamp(Math.Round(channels[3] / area), 0, 255);
            }
            return pixels;
        }

        private static byte[] Resize(ImageResult source, int size)
        {
            using var png = new MemoryStream();
            WritePng(source, size, size, png);
            return png.ToArray();
        }

        private static void WritePng(ImageResult source, int width, int height, Stream file, bool opaque = false, bool transparentOutside = false)
            => new ImageWriter().WritePng(ResizePixels(source, width, height, opaque, transparentOutside), width, height,
                opaque ? StbImageWriteSharp.ColorComponents.RedGreenBlue : StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha, file);

        private sealed class IconOutput(string root)
        {
            private readonly List<string> paths = [];

            internal void Write(string relativePath, Action<string> write)
            {
                string path = Path.Combine(root, relativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                write(path);
                paths.Add(relativePath);
            }

            internal void Png(string relativePath, ImageResult source, int size, bool opaque = false)
                => RectPng(relativePath, source, size, size, opaque);

            internal void RectPng(string relativePath, ImageResult source, int width, int height, bool opaque, bool transparentOutside = false)
                => Write(relativePath, path =>
                {
                    using var file = File.Create(path);
                    WritePng(source, width, height, file, opaque, transparentOutside);
                });

            internal void Text(string relativePath, string text)
                => Write(relativePath, path => File.WriteAllText(path, text + "\n"));

            internal void Json(string relativePath, object value)
                => Text(relativePath, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));

            internal void SaveList(string path)
                => Program.WriteAtomically(Path.GetFullPath(path), Encoding.UTF8.GetBytes(string.Join("\n", paths) + "\n"));
        }

        private static void WriteIco(string path, ImageResult source)
        {
            int[] sizes = [16, 24, 32, 48, 64, 72, 96, 128, 256];
            var images = sizes.Select(size => Resize(source, size)).ToArray();
            using var file = new BinaryWriter(File.Create(path));
            file.Write((ushort)0);
            file.Write((ushort)1);
            file.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                byte size = unchecked((byte)sizes[i]); // ICO encodes 256 as zero.
                file.Write(size);
                file.Write(size);
                file.Write((ushort)0);
                file.Write((ushort)1);
                file.Write((ushort)32);
                file.Write(images[i].Length);
                file.Write(offset);
                offset += images[i].Length;
            }
            foreach (var image in images) file.Write(image);
        }

        private static void WriteIcns(string path, ImageResult source)
        {
            var sizes = new[] { ("icp4", 16), ("icp5", 32), ("icp6", 64), ("ic07", 128), ("ic08", 256), ("ic09", 512), ("ic10", 1024) };
            var images = sizes.Select(row => Resize(source, row.Item2)).ToArray();
            using var file = File.Create(path);
            WriteChunkHeader(file, "icns", 8 + images.Sum(image => 8 + image.Length));
            for (int i = 0; i < sizes.Length; i++)
            {
                WriteChunkHeader(file, sizes[i].Item1, 8 + images[i].Length);
                file.Write(images[i]);
            }
        }

        private static void WriteChunkHeader(Stream file, string kind, int length)
        {
            Span<byte> header = stackalloc byte[8];
            Encoding.ASCII.GetBytes(kind, header[..4]);
            BinaryPrimitives.WriteInt32BigEndian(header[4..], length);
            file.Write(header);
        }
    }
}
