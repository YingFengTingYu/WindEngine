using WindEngine.Graphics.Imaging;
using WindEngine;
using WindEngine.Textures;
using WindEngine.Textures.Upload;

internal static class AssetReadbackEndianTests
{
    public static void Run()
    {
        const int width = 3, height = 3;
        byte[] rgba = Convert.FromHexString(
            "112233FFA1B2C3D400665580" +
            "0102030410203040B0C0D0E0" +
            "0000FF7F80706050F1F2F3F4");
        var texture = new PreparedTexture("rgba8888", [new(width, height, 0, rgba.Length, width * 4)], rgba, true);
        using var asset = new AssetImage(new DummyImage(width, height), width, height, texture.ReadPixels);
        Check(asset, 0xFF332211, 0xD4C3B2A1, 0x80556600,
                     0x04030201, 0x40302010, 0xE0D0C0B0,
                     0x7FFF0000, 0x50607080, 0xF4F3F2F1, 0x12345678);

        var region = new ImageView(asset, 1, 1, 2, 2);
        Check(region, 0x40302010, 0xE0D0C0B0, 0x50607080, 0xF4F3F2F1);
        Check(region, 0x40302010, 0xE0D0C0B0, 0x50607080);
    }

    public static void Ownership()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var other = new HeadlessGraphicsDriver(new TestHost());
        int reads = 0;
        bool reject = false;
        byte[] page = Enumerable.Range(0, 64).Select(i => (byte)i).ToArray();
        var texture = new PreparedTexture("rgba8888", [new(4, 4, 0, 64, 16)], page, true);
        var original = driver.CreateImage(4, 4);
        using var asset = new AssetImage(original, 3, 4, (rect, rgba) =>
        {
            reads++;
            if (reject) throw new IOException("Source unavailable");
            texture.ReadPixels(rect, rgba);
        });
        using var outer = driver.CreateImage(asset, 1, 1, 2, 3);
        using var inner = driver.CreateImage(outer, 1, 1, 1, 2);
        using var sibling = driver.CreateImage(asset, 0, 0, 1, 1);
        Expect<ArgumentException>(() => other.CreateImageCopy(inner));
        Expect<ArgumentException>(() => other.GetImageData(inner, [0]));
        Expect<ArgumentException>(() => other.SetImageData(inner, [0, 1]));
        Expect<ArgumentException>(() => driver.SetImageData(inner, [0]));
        Expect<ArgumentOutOfRangeException>(() => driver.SetImageData(inner, new Rect(1, 0, 1, 1), new byte[4]));
        driver.GetImageData(inner, []);
        driver.SetImageData(inner, Rect.Empty, Array.Empty<int>());
        if (reads != 0 || original.IsDisposed) throw new Exception("Validation touched the backing image.");
        using var copy = driver.CreateImageCopy(inner);
        Check(copy, 0x2b2a2928, 0x3b3a3938);
        if (reads != 1) throw new Exception("A cropped copy must read the source once.");

        reject = true;
        Expect<IOException>(() => driver.SetImageData(inner, [1, 2]));
        if (original.IsDisposed || inner.GetRenderSource() != original) throw new Exception("Read failure detached the page.");
        reject = false;
        driver.SetImageData(inner, null, new ushort[] { 0xf800, 0x001f });
        if (reads != 3 || !original.IsDisposed || !inner.SharesStorageWith(sibling))
            throw new Exception("Replacement lost a sibling or reloaded twice.");
        Check(inner, 0xff0000ff, 0xffff0000);
        Check(sibling, 0x03020100);
        Check(copy, 0x2b2a2928, 0x3b3a3938);
        int[] all = new int[16];
        driver.GetImageData(asset.GetRenderSource(), all);
        if (all[15] != 0x3f3e3d3c) throw new Exception("Partial upload changed padded texels.");
        driver.SetImageData(inner, [7, 8]);
        Check(inner, 7, 8);
        if (reads != 3) throw new Exception("Detached images must use the GPU.");
        asset.Dispose();
        Expect<ObjectDisposedException>(() => driver.GetImageData(inner, [0]));
        Expect<ObjectDisposedException>(() => driver.SetImageData(sibling, [0]));
        Check(copy, 0x2b2a2928, 0x3b3a3938);

        using var replace = new AssetImage(driver.CreateImage(1, 1), 1, 1, (_, _) => throw new Exception("Full overwrite reopened the bundle."));
        driver.SetImageData(replace, [123]);
        Check(replace, 123);
        using var blocks = new AssetImage(driver.CreateImage(4, 4), 4, 4, null, compressed: true);
        using var blockRegion = driver.CreateImage(blocks, 1, 1, 2, 2);
        Expect<NotSupportedException>(() => driver.CreateImageCopy(blockRegion));
        Expect<NotSupportedException>(() => driver.GetImageData(blockRegion, [0]));
        Expect<NotSupportedException>(() => driver.SetImageData(blockRegion, [1, 2, 3, 4]));
    }

    public static void SmallRegion()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        using var page = driver.CreateImage(1024, 1024);
        using var view = driver.CreateImage(page, 1022, 1022, 2, 2);
        int[] data = [1, 2, 3, 4];
        driver.SetImageData(view, data);
        for (int i = 0; i < 256; i++) driver.GetImageData(view, data);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 4096; i++) driver.GetImageData(view, data);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        if (bytes != 0 || data is not [1, 2, 3, 4]) throw new Exception($"View transfers allocated {bytes} bytes or changed pixels.");
    }

    private static void Expect<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name}");
    }

    private static void Check(Image image, params uint[] expected)
    {
        int[] data = new int[expected.Length];
        data.AsSpan().Fill(0x12345678);
        ((DeviceImage)image.GetRenderSource()).GraphicsDriver.GetImageData(image, data);
        for (int i = 0; i < data.Length; i++)
        {
            if (unchecked((uint)data[i]) != expected[i])
                throw new InvalidOperationException($"Packed pixel {i}: expected {expected[i]:X8}, got {data[i]:X8}.");
        }
    }

    private sealed class DummyImage(int width, int height) : DeviceImage(new HeadlessGraphicsDriver(new TestHost()), width, height)
    {
        protected override void ReleaseResource() => GraphicsDriver.Dispose();
    }
}
