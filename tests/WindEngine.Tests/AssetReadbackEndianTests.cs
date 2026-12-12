using WindEngine.Graphics.Imaging;
using WindEngine;
using WindEngine.Textures;

internal static class AssetReadbackEndianTests
{
    public static void Run()
    {
        const int width = 3, height = 3;
        byte[] rgba = Convert.FromHexString(
            "112233FFA1B2C3D400665580" +
            "0102030410203040B0C0D0E0" +
            "0000FF7F80706050F1F2F3F4");
        using var asset = new AssetImage(new DummyImage(width, height), width, height, () => rgba);
        Check(asset, 0xFF332211, 0xD4C3B2A1, 0x80556600,
                     0x04030201, 0x40302010, 0xE0D0C0B0,
                     0x7FFF0000, 0x50607080, 0xF4F3F2F1, 0x12345678);

        var region = new ImageView(asset, 1, 1, 2, 2);
        Check(region, 0x40302010, 0xE0D0C0B0, 0x50607080, 0xF4F3F2F1);
        Check(region, 0x40302010, 0xE0D0C0B0, 0x50607080);
    }

    private static void Check(Image image, params uint[] expected)
    {
        int[] data = new int[expected.Length];
        data.AsSpan().Fill(0x12345678);
        if (!AssetImage.ReadImmutable(image, data))
            throw new InvalidOperationException("CPU texture readback was not handled.");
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
