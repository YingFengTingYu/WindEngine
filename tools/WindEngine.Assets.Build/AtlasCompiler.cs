using WindEngine.Assets.Catalog;
using WindEngine.Graphics.Imaging;
using System.Globalization;
using System.Text.Json;
using System.Numerics;
using WindEngine.Build.Codecs;
using WindEngine.Textures.Formats;
using WindEngine.Textures.Layout;

namespace WindEngine.Build
{
    public static class AtlasCompiler
    {
        internal readonly record struct Sprite(string Id, int Width, int Height);
        internal sealed record Page(int Width, int Height, int Padding, List<(Sprite Entry, int X, int Y)> Sprites);

        public static IReadOnlyList<CompiledResource> Compile(JsonElement manifest, string directory, string defaultFormat = "rgba8888", int limit = 4096)
        {
            string encoding = TextureFormatInfo.CanonicalName((manifest.TryGetProperty("format", out var format) ? format.GetString() : defaultFormat).ToLowerInvariant());
            return TextureEncoders.IsHdr(encoding) ? Compile<float>(manifest, directory, encoding, limit) : Compile<byte>(manifest, directory, encoding, limit);
        }

        // Both the memory preflight and the encoder use exactly the same page layout.
        internal static List<Page> Layout(JsonElement manifest, int limit, IEnumerable<Sprite> sprites)
        {
            int maximum = manifest.TryGetProperty("maxSize", out JsonElement size) ? size.GetInt32() : 2048;
            int padding = manifest.TryGetProperty("padding", out JsonElement border) ? border.GetInt32() : 1;
            if (maximum < 4 || maximum > TextureLayout.MaxSide || padding < 1 || padding > 16)
            {
                throw new InvalidDataException("Invalid atlas dimensions/padding.");
            }

            maximum = 1 << BitOperations.Log2((uint)Math.Min(maximum, limit));
            var entries = sprites.OrderByDescending(entry => entry.Height).ThenByDescending(entry => entry.Width)
                .ThenBy(entry => entry.Id, StringComparer.Ordinal);
            List<Page> result = new();
            List<(Sprite Entry, int X, int Y)> page = new();
            int x = 0, y = 0, rowHeight = 0, usedWidth = 0;
            foreach (Sprite entry in entries)
            {
                int width = entry.Width + padding * 2, height = entry.Height + padding * 2;
                if (width > maximum || height > maximum)
                {
                    if (BitOperations.RoundUpToPowerOf2((uint)entry.Width) <= limit &&
                        BitOperations.RoundUpToPowerOf2((uint)entry.Height) <= limit)
                    {
                        Flush();
                        page.Add((entry, 0, 0));
                        usedWidth = entry.Width;
                        rowHeight = entry.Height;
                        Flush();
                        continue;
                    }
                    throw new InvalidDataException($"Sprite {entry.Id} cannot fit one texture. Resize the source or import large scenery as wind.tiled-image.");
                }

                if (x + width > maximum)
                {
                    x = 0;
                    y += rowHeight;
                    rowHeight = 0;
                }

                if (y + height > maximum)
                {
                    Flush();
                }

                page.Add((entry, x + padding, y + padding));
                x += width;
                usedWidth = Math.Max(usedWidth, x);
                rowHeight = Math.Max(rowHeight, height);
            }

            Flush();
            return result;
            void Flush()
            {
                if (page.Count == 0)
                {
                    return;
                }

                int width = (int)BitOperations.RoundUpToPowerOf2((uint)usedWidth);
                int height = (int)BitOperations.RoundUpToPowerOf2((uint)(y + rowHeight));
                result.Add(new(width, height, padding, page));
                page = new();
                x = y = rowHeight = usedWidth = 0;
            }
        }

        internal static ImageLayout ReadLayout(JsonElement sprite)
        {
            string id = sprite.GetProperty("id").GetString();
            var fields = new Dictionary<string, string>();
            foreach (var field in sprite.EnumerateObject())
            {
                if (ImageLayout.IsField(field.Name)) fields.Add(field.Name, field.Value.ToString());
                if (field.Name == "animInfo")
                {
                    if (field.Value.ValueKind != JsonValueKind.Object)
                        throw new InvalidDataException($"Expected an animInfo object for {id}.");
                    fields.Add(field.Name, field.Value.GetRawText());
                }
                if (field.Name == "invScale" || field.Name == "layout" && field.Value.ValueKind == JsonValueKind.Object &&
                    field.Value.TryGetProperty("invScale", out _))
                    throw new InvalidDataException($"Use logicalWidth and logicalHeight for {id}.");
            }
            return ImageLayout.Read(id, fields);
        }

        private static IReadOnlyList<CompiledResource> Compile<T>(JsonElement manifest, string directory, string encoding, int limit) where T : unmanaged, INumber<T>
        {
            string id = manifest.GetProperty("id").GetString();
            string group = manifest.GetProperty("group").GetString();
            var layouts = manifest.GetProperty("images").EnumerateArray().ToDictionary(
                item => item.GetProperty("id").GetString(), ReadLayout, StringComparer.Ordinal);
            var images = manifest.GetProperty("images").EnumerateArray().ToDictionary(
                item => item.GetProperty("id").GetString(),
                item => SourceImage.Read<T>(Path.GetFullPath(item.GetProperty("source").GetString(), directory)),
                StringComparer.Ordinal);
            var sprites = images.Select(i => new Sprite(i.Key, i.Value.Width, i.Value.Height));
            List<CompiledResource> result = new();
            int pageNumber = 0;
            foreach (var (width, height, padding, page) in Layout(manifest, limit, sprites))
            {
                T[] pixels = new T[checked(width * height * 4)];
                if (TextureEncoders.GetFormat(encoding).AlphaBits == 0)
                {
                    T opaque = typeof(T) == typeof(byte) ? T.CreateChecked(255) : T.One;
                    for (int i = 3; i < pixels.Length; i += 4) pixels[i] = opaque;
                }
                string pageId = id + "Page" + pageNumber++.ToString(CultureInfo.InvariantCulture);
                foreach (var (entry, left, top) in page)
                {
                    var image = images[entry.Id];
                    // Extrude edge pixels into the padding to prevent linear sampling bleeding.
                    for (int row = -Math.Min(top, padding); row < Math.Min(height - top, image.Height + padding); row++)
                    {
                        for (int column = -Math.Min(left, padding); column < Math.Min(width - left, image.Width + padding); column++)
                        {
                            image.Data.AsSpan((Math.Clamp(row, 0, image.Height - 1) * image.Width + Math.Clamp(column, 0, image.Width - 1)) * 4, 4).CopyTo(pixels.AsSpan(((top + row) * width + left + column) * 4, 4));
                        }
                    }

                    var properties = new AtlasRegion(pageId, left, top, image.Width, image.Height).ToProperties();
                    layouts[entry.Id].Write(properties);
                    result.Add(new(entry.Id, group, "wind.image", 1, ReadOnlyMemory<byte>.Empty, properties, Dependencies: [pageId]));
                }

                var pageProperties = manifest.TryGetProperty("mipmaps", out var mipmaps) && bool.Parse(mipmaps.ToString())
                    ? new Dictionary<string, string> { ["mipmaps"] = "true" } : null;
                result.Add(BundleImageCompiler.EncodePixels(pageId, group, width, height, pixels, encoding, pageProperties, limit, atlasPage: true));
            }
            return result;
        }
    }
}
