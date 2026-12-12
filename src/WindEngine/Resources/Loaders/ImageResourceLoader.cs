using StbImageSharp;
using WindEngine.Assets;
using WindEngine.Assets.Catalog;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Resources.Loading;
using WindEngine.Textures;
using WindEngine.Textures.Cache;
using WindEngine.Textures.Conversion;
using WindEngine.Textures.Layout;
using WindEngine.Textures.Upload;

namespace WindEngine.Resources.Loaders;

public sealed class ImageResourceLoader : IResourceLoader<Image>, IResourcePreparer
{
    private readonly IGraphicsDriver driver;
    private readonly TextureConversionCache cache;
    private readonly ResourcePreparation atlas;

    public ImageResourceLoader(RenderContext render, string cacheDirectory = null) : this(render, cacheDirectory, null) { }

    internal ImageResourceLoader(RenderContext render, string cacheDirectory, TextureConversionCache cache)
    {
        driver = render.GraphicsDriver;
        atlas = new ResourcePreparation(0, null, Load);
        this.cache = cache ?? new(TextureConversionCache.DirectoryFor(cacheDirectory));
    }

    public string Type => "wind.image";
    public int FormatVersion => 1;
    public ResourcePayloadUsage PayloadUsage => ResourcePayloadUsage.Transient;

    ResourcePreparation IResourcePreparer.Plan(IResourcePackage source, ResourceDescriptor descriptor)
    {
        if (source is not AssetPackage package) return null;
        if (descriptor.Properties.ContainsKey("atlas")) return atlas;

        var blob = package.Describe(descriptor, out var info);
        if (info == null) return null;
        var plan = TextureUploadPlanner.PlanForDevice(driver as IAssetTextureDriver, info, blob.Length);
        bool borrow = driver is IAssetTextureDriver { ConsumesUploadBeforeReturn: true };
        long bytes = package.WorkerSafe ? TextureMemory.Estimate(plan, blob) : 0;

        ResourcePayload ReadBlob(bool pooled, int capacity) => package.Read(blob, pooled, capacity);
        ResourcePayload Read() => TextureConverter.Read(plan, cache, blob, ReadBlob, borrow);
        void Reload(Rect region, Span<byte> rgba)
        {
            using var pixels = Read();
            plan.Prepared(pixels.Bytes).ReadPixels(region, rgba);
        }

        return new(bytes, Read, (context, payload) =>
        {
            var texture = plan.Prepared(payload.Bytes);
            var level = texture.Levels[0];
            int width = ContentSize(context.Descriptor, "contentWidth", level.Width);
            int height = ContentSize(context.Descriptor, "contentHeight", level.Height);
            bool compressed = !TextureLayout.IsPixelLayout(texture.Encoding);
            bool immutable = !compressed && (texture.Levels.Length > 1 ||
                driver is IAssetTextureDriver gpu && gpu.NeedsAssetPixelSource(texture.Encoding));
            var image = TextureUploader.Upload(driver, texture);
            try { return new AssetImage(image, width, height, immutable ? Reload : null, compressed); }
            catch { image.Dispose(); throw; }
        });
    }

    private static int ContentSize(ResourceDescriptor descriptor, string key, int physical)
    {
        if (!descriptor.Properties.TryGetValue(key, out var value)) return physical;
        if (!int.TryParse(value, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out int size) || size < 1 || size > physical)
            throw new InvalidDataException($"Invalid {key} for {descriptor.Id}.");
        return size;
    }

    public Image Load(ResourceLoadContext context, ResourcePayload payload)
    {
        if (AtlasRegion.TryRead(context.Descriptor, out var region))
        {
            var parent = context.Require<Image>(context.Resolve(region.Parent));
            if (region.X < 0 || region.Y < 0 || region.Width < 1 || region.Height < 1 ||
                region.X > parent.PixelWidth - region.Width || region.Y > parent.PixelHeight - region.Height)
                throw new InvalidDataException($"Atlas region is outside its parent: {context.Descriptor.Id}");
            return driver.CreateImage(parent, region.X, region.Y, region.Width, region.Height);
        }

        using var stream = payload.OpenRead();
        var decoded = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
        var pixels = decoded.Data;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int alpha = pixels[i + 3];
            for (int c = i; c < i + 3; c++) pixels[c] = (byte)((pixels[c] * alpha + 127) / 255);
        }
        var image = driver.CreateImage(decoded.Width, decoded.Height);
        try { driver.SetImageData(image, null, pixels); return image; }
        catch { image.Dispose(); throw; }
    }
}
