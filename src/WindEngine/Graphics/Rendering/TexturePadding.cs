namespace WindEngine.Graphics.Rendering;

/// <summary>Replicate the final texel into the first padding texel for bilinear sampling.
/// Partial writes only update the borders they touch. Channels may be RGBA or BGRA.</summary>
internal static class TexturePadding
{
    internal static byte[] ExtendBorder(ReadOnlySpan<byte> source, ref int width, ref int height,
        bool right, bool bottom)
    {
        int pitch = checked(width * 4);
        int stride = checked(pitch + (right ? 4 : 0));
        var result = new byte[checked(stride * (height + (bottom ? 1 : 0)))];
        for (int row = 0; row < height; row++)
        {
            var line = result.AsSpan(row * stride, stride);
            source.Slice(row * pitch, pitch).CopyTo(line);
            if (right) line.Slice(pitch - 4, 4).CopyTo(line[pitch..]);
        }
        if (bottom) result.AsSpan((height - 1) * stride, stride).CopyTo(result.AsSpan(height * stride));
        if (right) width++;
        if (bottom) height++;
        return result;
    }
}
