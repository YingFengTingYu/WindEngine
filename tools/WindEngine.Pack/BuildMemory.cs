using System.Globalization;
using System.Text.Json;
using WindEngine.Build.Codecs;
using WindEngine.Build.Textures;
using WindEngine.Textures.Formats;

namespace WindEngine.Build;

// Estimates are deliberately based on a cold compile. A warm cache must not
// allow a workload that would exceed the same limit on a clean build machine.
internal sealed class BuildMemory(string defaultFormat, int maxSide, int jobs, int? limitMiB)
{
    public int Jobs { get; } = jobs;
    public long? BudgetBytes { get; } = limitMiB * 1048576L;
    public long PeakReservedBytes { get; private set; }
    public int PeakInFlight { get; private set; }
    public int MemoryWaits { get; internal set; }
    public string LargestJobId { get; private set; }
    public long LargestJobBytes { get; private set; }
    public int UnestimatedJobs { get; private set; }

    internal long Check(string id, long? estimate)
    {
        if (estimate == null) UnestimatedJobs++;
        long bytes = estimate ?? 0;
        if (bytes > BudgetBytes)
            throw new InvalidDataException($"windpack : error WIND003: Build memory estimate for '{id}' is {bytes} bytes, " +
                $"above the {BudgetBytes} byte limit. Reduce the source size or raise --build-memory-mib.");
        if (bytes > LargestJobBytes)
        {
            LargestJobBytes = bytes;
            LargestJobId = id;
        }
        return bytes;
    }

    internal void Record(long reserved, int count)
    {
        PeakReservedBytes = Math.Max(PeakReservedBytes, reserved);
        PeakInFlight = Math.Max(PeakInFlight, count);
    }

    private static int PixelSize(string encoding) => TextureEncoders.IsHdr(encoding) ? 16 : 4;

    // Reserve the padded working image and encoded output. Generating a mip chain
    // also retains the growing stream and its final copy.
    private static long WorkingBytes(string id, int width, int height, string encoding, bool page, bool mips, int sideLimit)
    {
        var layout = TextureBuildLayout.Create(id, width, height, encoding, sideLimit, page);
        return checked((long)layout.Width * layout.Height * PixelSize(encoding) * (mips ? 4 : 2));
    }

    internal long? Estimate(ResourceBuildInput input, IResourceCompiler compiler, bool page)
    {
        if (compiler != null && compiler is not (BundleImageCompiler or PassthroughCompiler or
            FontCompiler or FontStyleCompiler or LocalizationCompiler)) return null;
        long length = new FileInfo(input.SourceFile).Length;
        if (compiler is PassthroughCompiler) return checked(length * 2);
        if (compiler is FontCompiler or FontStyleCompiler or LocalizationCompiler) return checked(length * 6);
        if (compiler != null && Path.GetExtension(input.SourceFile).Equals(".ktx2", StringComparison.OrdinalIgnoreCase))
            return checked(length * 2);

        var (width, height) = SourceImage.Dimensions(input.SourceFile);
        var props = input.Properties;
        string encoding = TextureFormatInfo.CanonicalName((props.GetValueOrDefault("format") ?? defaultFormat).ToLowerInvariant());
        // Source pixels are decoded at full resolution even when we resize or tile.
        long decoded = checked((long)width * height * PixelSize(encoding));
        int sideLimit = maxSide;
        if (compiler == null)
        {
            int side = props.TryGetValue("maxSize", out string size)
                ? Math.Min(maxSide, int.Parse(size, CultureInfo.InvariantCulture)) : maxSide;
            width = Math.Min(side, checked(width + 2));
            height = Math.Min(side, checked(height + 2));
        }
        else
        {
            sideLimit = ((BundleImageCompiler)compiler).LimitFor(input);
            if (Math.Max(width, height) > sideLimit && props.GetValueOrDefault("oversize") == "resize")
                (width, height) = TexturePixels.ScaledDimensions(width, height, sideLimit);
            page |= props.GetValueOrDefault("atlasPage") == "true";
        }
        bool mips = bool.Parse(props.GetValueOrDefault("mipmaps") ?? "false");
        return checked(length + 2 * decoded + WorkingBytes(input.Id, width, height, encoding, page, mips, sideLimit));
    }

    internal long EstimateAtlas(JsonElement atlas, string directory)
    {
        string id = atlas.GetProperty("id").GetString();
        string encoding = TextureFormatInfo.CanonicalName((atlas.TryGetProperty("format", out var fmt)
            ? fmt.GetString() : defaultFormat).ToLowerInvariant());
        bool mips = atlas.TryGetProperty("mipmaps", out var mip) && bool.Parse(mip.ToString());
        long decoded = 0, scratch = 0;
        var sprites = new List<AtlasCompiler.Sprite>();
        foreach (var item in atlas.GetProperty("images").EnumerateArray())
        {
            string file = Path.GetFullPath(item.GetProperty("source").GetString(), directory);
            var (width, height) = SourceImage.Dimensions(file);
            long bytes = checked((long)width * height * PixelSize(encoding));
            decoded = checked(decoded + bytes);
            scratch = Math.Max(scratch, checked(new FileInfo(file).Length + bytes));
            sprites.Add(new(item.GetProperty("id").GetString(), width, height));
        }
        // All sprites and completed pages remain live, but only one page is being encoded.
        long retained = 0;
        foreach (var page in AtlasCompiler.Layout(atlas, maxSide, sprites))
        {
            long working = WorkingBytes(id, page.Width, page.Height, encoding, true, mips, maxSide);
            scratch = Math.Max(scratch, checked(retained + working));
            retained = checked(retained + working / 2);
        }
        return checked(decoded + scratch);
    }
}
