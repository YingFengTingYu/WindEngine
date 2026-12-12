using WindEngine.Graphics.Imaging;
using WindEngine;
using WindEngine.Resources;
using WindEngine.Textures;
using WindEngine.Textures.Cache;
using WindEngine.Textures.Conversion;
using WindEngine.Textures.Decoding;
using WindEngine.Textures.Pixels;
using WindEngine.Textures.Upload;

internal static class PackedTextureEndianTests
{
    public static void Run()
    {
        RoundTrip("rgb565", "BB1C", "1896DEFF", "bgr565", "A3DC");
        RoundTrip("rgba4444", "3412", "11223344", "argb4444", "2341");
        RoundTrip("rgba4444", "3412", "11223344", "bgra4444", "1432");
        RoundTrip("rgba5551", "01F8", "FF0000FF", "argb1555", "00FC");
        RoundTrip("rgba5551", "3E00", "0000FF00", "argb1555", "1F00");

        Equal(PixelConverter.ExpandPackedPixels([0x1CBB], 1, 1, PixelFormat.kPixelFormat_RGB565),
              "1896DEFF", "native ushort input");

        // Mip 1 is physically first. There is a two-byte gap before mip 0.
        // Expansion must process backwards without corrupting unread input.
        var info = new AssetTextureInfo("rgba4444", "straight", "linear", [new(2, 1, 4, 4, 4), new(1, 1, 0, 2, 2)]);
        byte[] source = Convert.FromHexString("5634FFFF34127856");
        var plan = TextureUploadPlanner.PlanForDevice(new Target("bgra8888"), info, source.Length);
        byte[] storage = new byte[plan.Capacity];
        source.CopyTo(storage, 0);
        using var owned = new ResourcePayload(storage, null, source.Length) { Texture = info };
        var expanded = TextureConverter.Prepare(plan, owned, new TextureConversionCache(null));
        if (!expanded.Data.Equals(storage.AsMemory(0, plan.UploadLength)))
            throw new InvalidOperationException("Packed mips did not expand into the original buffer.");
        Equal(expanded.Data.Span, "554433663322114477665588", "out-of-order mip expansion");

        byte[] rgba8888 = new byte[4];
        TextureDecoder.Decode("rgba8888", Convert.FromHexString("12345678"),
            new AssetMip(1, 1, 0, 4, 4), 0, rgba8888);
        Equal(rgba8888, "12345678", "RGBA8888 texture cache bytes");
    }

    private static void RoundTrip(string sourceLayout, string sourceHex, string rgba, string packedTarget, string packedHex)
    {
        byte[] source = Convert.FromHexString(sourceHex);
        AssetMip[] mips = [new(1, 1, 0, 2, 2)];
        var info = new AssetTextureInfo(sourceLayout, "straight", "linear", mips);
        Equal(AssetImage.Decode(new(sourceLayout, mips, source, true)), rgba, sourceLayout + " decode");
        var cache = new TextureConversionCache(null);
        foreach (var (target, expected) in new[] { (packedTarget, packedHex), ("rgba8888", rgba) })
        {
            using var payload = new ResourcePayload(source) { Texture = info };
            var plan = TextureUploadPlanner.PlanForDevice(new Target(target), info, source.Length);
            var prepared = TextureConverter.Prepare(plan, payload, cache);
            if (prepared.Encoding != target)
                throw new InvalidOperationException($"Expected {target}, got {prepared.Encoding}.");
            Equal(prepared.Data.Span, expected, sourceLayout + " to " + target);
            Equal(AssetImage.Decode(prepared), rgba, target + " readback");
            Equal(source, sourceHex, "shared source must remain unchanged");
        }
    }

    private static void Equal(ReadOnlySpan<byte> actual, string hex, string step)
    {
        if (!actual.SequenceEqual(Convert.FromHexString(hex)))
            throw new InvalidOperationException($"{step}: expected {hex}, got {Convert.ToHexString(actual)}.");
    }

    private sealed class Target(string layout) : IAssetTextureDriver
    {
        public bool SupportsAssetTexture(string encoding, IReadOnlyList<AssetMip> mips) => encoding == layout;
        public DeviceImage CreateAssetTexture(string encoding, IReadOnlyList<AssetMip> mips, ReadOnlyMemory<byte> data)
            => throw new NotSupportedException();
    }
}
