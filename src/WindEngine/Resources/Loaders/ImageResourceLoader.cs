#nullable enable annotations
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

    public ImageResourceLoader(RenderContext render, string? cacheDirectory = null) : this(render, cacheDirectory, null) { }

    internal ImageResourceLoader(RenderContext render, string? cacheDirectory, TextureConversionCache cache)
    {
        driver = render.GraphicsDriver;
        atlas = new ResourcePreparation(0, null, Load);
        this.cache = cache ?? new(TextureConversionCache.DirectoryFor(cacheDirectory));
    }

    public string Type => "wind.image";
    public bool CanShareAcrossViews => true;
    public int FormatVersion => 1;
    public ResourcePayloadUsage PayloadUsage => ResourcePayloadUsage.Transient;

    ResourcePreparation IResourcePreparer.Plan(IResourcePackage source, ResourceDescriptor descriptor)
    {
        if (descriptor.Properties.ContainsKey("atlas")) return atlas;
        if (source is not AssetPackage package) return PlanEncoded(source, descriptor);
        var blob = package.Describe(descriptor, out var info);
        if (info == null) return PlanEncoded(source, descriptor);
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

        var first = plan.UploadLevels[0];
        int width = ContentSize(descriptor, "contentWidth", first.Width);
        int height = ContentSize(descriptor, "contentHeight", first.Height);
        bool resized = descriptor.Properties.ContainsKey("logicalWidth") || descriptor.Properties.ContainsKey("logicalHeight");
        int logicalWidth = width, logicalHeight = height;
        if (resized)
        {
            logicalWidth = ContentSize(descriptor, "logicalWidth", int.MaxValue);
            logicalHeight = ContentSize(descriptor, "logicalHeight", int.MaxValue);
            int longest = Math.Max(logicalWidth, logicalHeight), physical = Math.Max(width, height);
            long Scaled(int size) => ((long)size * physical + longest - 1) / longest;
            if (!descriptor.Properties.ContainsKey("logicalWidth") || !descriptor.Properties.ContainsKey("logicalHeight") ||
                longest < physical || Scaled(logicalWidth) != width || Scaled(logicalHeight) != height)
                throw new InvalidDataException($"Invalid logical size for {descriptor.Id}.");
        }
        AssetImage Sized(AssetImage image)
        {
            if (resized) image.SetAssetSize(logicalWidth, logicalHeight);
            return image;
        }
        bool compressed = !TextureLayout.IsPixelLayout(plan.UploadEncoding);
        bool immutable = !compressed && (plan.UploadLevels.Length > 1 ||
            driver is IAssetTextureDriver gpu && gpu.NeedsAssetPixelSource(plan.UploadEncoding));
        var memory = driver.RenderDevice.Memory;
        DeviceImage Restore()
        {
            using var payload = Read();
            memory.MakeRoom(plan.UploadLength);
            return TextureUploader.Upload(driver, plan.Prepared(payload.Bytes));
        }

        if (memory.DefaultResidency == TextureResidency.OnDemand)
            return new(0, null, (_, _) => Sized(AssetImage.Deferred(driver, first.Width, first.Height,
                width, height, immutable ? Reload : null, compressed, Restore)));

        return new(bytes, Read, (_, payload) =>
        {
            memory.MakeRoom(plan.UploadLength);
            var image = TextureUploader.Upload(driver, plan.Prepared(payload.Bytes));
            try { return Sized(new AssetImage(driver, image, width, height, immutable ? Reload : null, compressed, Restore, memory.DefaultResidency)); }
            catch { image.Dispose(); throw; }
        });
    }

    private ResourcePreparation PlanEncoded(IResourcePackage package, ResourceDescriptor descriptor)
    {
        ResourcePayload Read() => package.Acquire(descriptor, ResourcePayloadUsage.Transient);
        DeviceImage Restore()
        {
            using var payload = Read();
            return Decode(payload);
        }
        return new(0, Read, (_, payload) =>
        {
            var policy = driver.RenderDevice.Memory.DefaultResidency;
            if (policy == TextureResidency.OnDemand)
            {
                using var stream = payload.OpenRead();
                if (ImageInfo.FromStream(stream) is not { Width: > 0, Height: > 0 } info)
                    throw new InvalidDataException($"Invalid image: {descriptor.Id}");
                return AssetImage.Deferred(driver, info.Width, info.Height, info.Width, info.Height, null, false, Restore);
            }
            var image = Decode(payload);
            try { return new AssetImage(driver, image, image.PixelWidth, image.PixelHeight, null, false, Restore, policy); }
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

        return Decode(payload);
    }

    private DeviceImage Decode(ResourcePayload payload)
    {
        using var stream = payload.OpenRead();
        var decoded = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
        var pixels = decoded.Data;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int alpha = pixels[i + 3];
            for (int c = i; c < i + 3; c++) pixels[c] = (byte)((pixels[c] * alpha + 127) / 255);
        }
        driver.RenderDevice.Memory.MakeRoom(pixels.Length);
        var image = driver.CreateImage(decoded.Width, decoded.Height);
        try { driver.SetImageData(image, null, pixels); return image; }
        catch { image.Dispose(); throw; }
    }
}
