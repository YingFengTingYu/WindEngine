using System.Globalization;
using System.Text.Json;
using System.Numerics;
using WindEngine.Assets;

namespace WindEngine.Build
{
    public static class AtlasCompiler
    {
        private sealed record Entry<T>(string Id, SourceImage.Pixels<T> Image);
        public static IReadOnlyList<CompiledResource> Compile(JsonElement manifest, string directory, string defaultFormat = "rgba8888", int limit = 4096)
        {
            string encoding = AssetTextureCodec.CanonicalName((manifest.TryGetProperty("format", out var format) ? format.GetString() : defaultFormat).ToLowerInvariant());
            return AssetTextureCodec.IsHdr(encoding) ? Compile<float>(manifest, directory, encoding, limit) : Compile<byte>(manifest, directory, encoding, limit);
        }

        private static IReadOnlyList<CompiledResource> Compile<T>(JsonElement manifest, string directory, string encoding, int limit) where T : unmanaged, INumber<T>
        {
            string id = manifest.GetProperty("id").GetString();
            string group = manifest.GetProperty("group").GetString();
            int maximum = manifest.TryGetProperty("maxSize", out JsonElement size) ? size.GetInt32() : 2048;
            int padding = manifest.TryGetProperty("padding", out JsonElement border) ? border.GetInt32() : 1;
            if (maximum < 4 || maximum > 4096 || padding < 1 || padding > 16)
            {
                throw new InvalidDataException("Invalid atlas dimensions/padding.");
            }

            maximum = 1 << BitOperations.Log2((uint)Math.Min(maximum, limit));
            Entry<T>[] entries = manifest.GetProperty("images").EnumerateArray().Select(item => new Entry<T>(item.GetProperty("id").GetString(), SourceImage.Read<T>(Path.GetFullPath(item.GetProperty("source").GetString(), directory)))).OrderByDescending(entry => entry.Image.Height).ThenByDescending(entry => entry.Image.Width).ThenBy(entry => entry.Id, StringComparer.Ordinal).ToArray();
            List<CompiledResource> result = new();
            List<(Entry<T> Entry, int X, int Y)> page = new();
            int pageNumber = 0, x = 0, y = 0, rowHeight = 0, usedWidth = 0;
            foreach (Entry<T> entry in entries)
            {
                int width = entry.Image.Width + padding * 2, height = entry.Image.Height + padding * 2;
                if (width > maximum || height > maximum)
                {
                    if (BitOperations.RoundUpToPowerOf2((uint)entry.Image.Width) <= limit &&
                        BitOperations.RoundUpToPowerOf2((uint)entry.Image.Height) <= limit)
                    {
                        Flush();
                        page.Add((entry, 0, 0));
                        usedWidth = entry.Image.Width;
                        rowHeight = entry.Image.Height;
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
                T[] pixels = new T[checked(width * height * 4)];
                if (AssetTextureCodec.Format(encoding).AlphaBits == 0)
                {
                    T opaque = typeof(T) == typeof(byte) ? T.CreateChecked(255) : T.One;
                    for (int i = 3; i < pixels.Length; i += 4) pixels[i] = opaque;
                }
                string pageId = id + "Page" + pageNumber++.ToString(CultureInfo.InvariantCulture);
                foreach ((Entry<T> entry, int left, int top) in page)
                {
                    var image = entry.Image;
                    // Extrude edge pixels into the padding to prevent linear sampling bleeding.
                    for (int row = -Math.Min(top, padding); row < Math.Min(height - top, image.Height + padding); row++)
                    {
                        for (int column = -Math.Min(left, padding); column < Math.Min(width - left, image.Width + padding); column++)
                        {
                            image.Data.AsSpan((Math.Clamp(row, 0, image.Height - 1) * image.Width + Math.Clamp(column, 0, image.Width - 1)) * 4, 4).CopyTo(pixels.AsSpan(((top + row) * width + left + column) * 4, 4));
                        }
                    }

                    Dictionary<string, string> properties = new()
                    {
                        ["atlas"] = pageId,
                        ["x"] = left.ToString(CultureInfo.InvariantCulture),
                        ["y"] = top.ToString(CultureInfo.InvariantCulture),
                        ["width"] = image.Width.ToString(CultureInfo.InvariantCulture),
                        ["height"] = image.Height.ToString(CultureInfo.InvariantCulture)
                    };
                    result.Add(new(entry.Id, group, "wind.image", 1, new byte[] { 0 }, properties, Dependencies: [pageId]));
                }

                result.Add(BundleImageCompiler.EncodePixels(pageId, group, width, height, pixels, encoding, null, limit, atlasPage: true));
                page.Clear();
                x = y = rowHeight = usedWidth = 0;
            }
        }
    }
}
