using WindEngine;
using WindEngine.Assets.Catalog;
using WindEngine.Resources;
using WindEngine.Textures.Cache;
using WindEngine.Textures.Conversion;
using WindEngine.Textures.Pixels;
using WindEngine.Textures.Upload;

internal static class TextureFixture
{
    internal static PreparedTexture Prepare(TexturePlan plan, ResourcePayload input, TextureConversionCache cache)
    {
        if (plan.CacheEncoding == null) return plan.Prepared(PixelConverter.PrepareLayout(plan, input.Bytes, input.WritableStorage));
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input.Bytes.Span));
        var blob = new AssetBlob(hash, 0, input.Bytes.Length, input.Bytes.Length, false);
        using var output = TextureConverter.Read(plan, cache, blob, (_, _) => new ResourcePayload(input.Bytes), false);
        return plan.Prepared(output.Bytes);
    }

    internal static byte[] Decode(PreparedTexture texture)
    {
        var top = texture.Levels[0];
        var pixels = new byte[checked(top.Width * top.Height * 4)];
        texture.ReadPixels(new Rect(0, 0, top.Width, top.Height), pixels);
        return pixels;
    }
}
