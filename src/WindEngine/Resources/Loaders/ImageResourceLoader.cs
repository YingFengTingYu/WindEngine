using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using StbImageSharp;
using WindEngine.Textures;
using WindEngine.Textures.Cache;
using WindEngine.Textures.Conversion;
using WindEngine.Textures.Layout;
using WindEngine.Textures.Upload;

namespace WindEngine.Resources
{
    public sealed class ImageResourceLoader : IResourceLoader<Image>, IResourcePreparer
    {
        private readonly RenderContext render;
        internal bool CanBorrowUpload => render.GraphicsDriver is IAssetTextureDriver { ConsumesUploadBeforeReturn: true };
        internal TextureConversionCache ConversionCache { get; }

        public ImageResourceLoader(RenderContext render, string cacheDirectory = null) : this(render, cacheDirectory, null) { }

        internal ImageResourceLoader(RenderContext render, string cacheDirectory, TextureConversionCache cache)
        {
            this.render = render;
            ConversionCache = cache ?? new(TextureConversionCache.DirectoryFor(cacheDirectory));
        }

        internal TexturePlan Plan(AssetTextureInfo info, int length) => TextureUploadPlanner.Plan(render.GraphicsDriver, info, length);
        public string Type => "wind.image";
        public int FormatVersion => 1;
        public ResourcePayloadUsage PayloadUsage => ResourcePayloadUsage.Transient;

        ResourcePreparation? IResourcePreparer.Plan(Assets.AssetPackage package, ResourceDescriptor descriptor)
            => PlanSource(package, descriptor);

        private ResourcePreparation? PlanSource(Assets.AssetPackage package, ResourceDescriptor descriptor)
        {
            if (descriptor.Properties.ContainsKey("atlas"))
                return new(0, _ => new ResourcePayload(ReadOnlyMemory<byte>.Empty));
            var blob = package.Describe(descriptor, out var info);
            if (info == null) return null;
            var plan = Plan(info, blob.Length);
            bool borrow = CanBorrowUpload;
            long bytes = TextureMemory.Estimate(plan, blob, info);
            return new(bytes, buffers => TextureConverter.Read(plan, ConversionCache,
                buffers, null, blob, info, borrow, package));
        }

        private static Func<byte[]> Snapshot(PreparedTexture texture)
        {
            var owned = texture with { Data = texture.Data.ToArray() };
            return () => AssetImage.Decode(owned);
        }

        public Image Load(ResourceLoadContext context, ResourcePayload payload)
        {
            if (Assets.AtlasRegion.TryRead(context.Descriptor, out var region))
                return region.CreateImage(context, render.GraphicsDriver);

            if (payload.Texture != null)
            {
                var texture = payload.Prepared ?? TextureConverter.Prepare(Plan(payload.Texture, payload.Bytes.Length), payload, ConversionCache);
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
                bool compressed = !TextureLayout.IsPixelLayout(texture.Encoding);
                if (!compressed && (texture.Levels.Length > 1 || render.GraphicsDriver is IAssetTextureDriver gpu && gpu.NeedsAssetPixelSource(texture.Encoding)))
                {
                    var descriptor = context.Descriptor;
                    var package = context.Package;
                    reload = package == null ? Snapshot(texture) : () =>
                    {
                        using var bytes = package.Read(PlanSource(package, descriptor).Value);
                        return AssetImage.Decode(bytes.Prepared.Value);
                    };
                }
                var textureImage = TextureUploader.Upload(render.GraphicsDriver, texture);
                return new AssetImage(textureImage, width, height, reload, compressed);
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
}
