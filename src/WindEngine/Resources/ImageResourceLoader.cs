using StbImageSharp;

namespace WindEngine
{
    public sealed class ImageResourceLoader : IResourceLoader<Image>
    {
        private readonly RenderContext render;
        internal bool CanBorrowUpload => render.GraphicsDriver is Assets.IAssetTextureDriver { ConsumesUploadBeforeReturn: true };
        internal Assets.TextureConversionCache ConversionCache { get; }

        public ImageResourceLoader(RenderContext render, string cacheDirectory = null) : this(render, cacheDirectory, null) { }

        internal ImageResourceLoader(RenderContext render, string cacheDirectory, Assets.TextureConversionCache cache)
        {
            this.render = render;
            ConversionCache = cache ?? new(Assets.TextureConversionCache.DirectoryFor(cacheDirectory));
        }

        internal Assets.TexturePlan Plan(Assets.AssetTextureInfo info, int length) => Assets.AssetTextureUpload.Plan(render.GraphicsDriver, info, length);
        public string Type => "wind.image";
        public int FormatVersion => 1;

        private static Func<byte[]> Snapshot(Assets.PreparedTexture texture)
        {
            var owned = texture with { Data = texture.Data.ToArray() };
            return () => Assets.AssetImage.Decode(owned);
        }

        public Image Load(ResourceLoadContext context, ResourcePayload payload)
        {
            if (context.Descriptor.Properties.TryGetValue("atlas", out string parentId))
            {
                Image parent = context.Require<Image>(parentId.Contains(':') ? ResourceId.Parse(parentId) : new ResourceId(context.Descriptor.Id.Package, parentId));
                int Number(string key) => int.Parse(context.Descriptor.Properties[key], System.Globalization.CultureInfo.InvariantCulture);
                int x = Number("x"), y = Number("y"), width = Number("width"), height = Number("height");
                if (x < 0 || y < 0 || width < 1 || height < 1 || x > parent.Width - width || y > parent.Height - height)
                {
                    throw new InvalidDataException($"Atlas region is outside its parent: {context.Descriptor.Id}");
                }

                return render.GraphicsDriver.CreateImage(parent, x, y, width, height);
            }

            if (payload.Texture != null)
            {
                var texture = payload.Prepared ?? Assets.AssetTextureUpload.Prepare(Plan(payload.Texture, payload.Bytes.Length), payload, ConversionCache);
                var level = texture.Levels[0];
                int ContentSize(string key, int physical)
                {
                    if (!context.Descriptor.Properties.TryGetValue(key, out var value)) return physical;
                    if (!int.TryParse(value, System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out int size) || size < 1 || size > physical)
                        throw new InvalidDataException($"Invalid {key} for {context.Descriptor.Id}.");
                    return size;
                }
                int width = ContentSize("contentWidth", level.Width);
                int height = ContentSize("contentHeight", level.Height);
                Func<byte[]> reload = null;
                bool compressed = !Assets.AssetTextureUpload.IsPixelLayout(texture.Encoding);
                if (!compressed && (texture.Levels.Length > 1 || render.GraphicsDriver is Assets.IAssetTextureDriver gpu && gpu.NeedsAssetPixelSource(texture.Encoding)))
                {
                    var descriptor = context.Descriptor;
                    var package = context.Package;
                    reload = package == null ? Snapshot(texture) : () =>
                    {
                        using var bytes = package.Acquire(descriptor, this);
                        return Assets.AssetImage.Decode(bytes.Prepared.Value);
                    };
                }
                var textureImage = Assets.AssetTextureUpload.Upload(render.GraphicsDriver, texture);
                payload.ReleaseBytes();
                return new Assets.AssetImage(textureImage, width, height, reload, compressed);
            }

            if (payload.Image != null)
            {
                return payload.Image;
            }

            using ReadOnlyMemoryStream stream = new(payload.Bytes);
            ImageResult decoded = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
            int[] pixels = new int[checked(decoded.Width * decoded.Height)];
            for (int i = 0; i < pixels.Length; i++)
            {
                int offset = i * 4;
                int alpha = decoded.Data[offset + 3];
                pixels[i] = alpha << 24 | (decoded.Data[offset + 2] * alpha + 127) / 255 << 16 | (decoded.Data[offset + 1] * alpha + 127) / 255 << 8 | (decoded.Data[offset] * alpha + 127) / 255;
            }

            DeviceImage image = render.GraphicsDriver.CreateImage(decoded.Width, decoded.Height);
            try
            {
                render.GraphicsDriver.SetImageData(image, pixels);
                return image;
            }
            catch
            {
                image.Dispose();
                throw;
            }
        }
    }

    public sealed class RenderEffectResourceLoader : IResourceLoader<RenderEffectDefinition>
    {
        public string Type => "wind.effect";
        public int FormatVersion => 1;

        public RenderEffectDefinition Load(ResourceLoadContext context, ResourcePayload payload)
        {
            RenderEffectDefinition definition = new();
            if (!definition.LoadFromMemory(payload.Bytes, context.Descriptor.Path))
            {
                throw new InvalidDataException(definition.LastError);
            }

            return definition;
        }
    }
}
