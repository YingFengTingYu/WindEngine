using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using ManagedCodecs;
using CodecPixels = ManagedCodecs.PixelFormat;

namespace WindEngine.Video.Managed;

internal sealed class VideoPicture(IGraphicsDriver graphics, IVideoAlphaTrack? alpha) : IDisposable
{
    private DeviceImage image;
    private byte[] rgba;
    internal int? Width => alpha?.Width ?? Frame?.Width;
    internal int? Height => alpha?.Height ?? Frame?.Height;
    internal Image Frame { get; private set; }
    internal void Hide() => Frame = null;

    internal void Present(VideoFrame frame, VideoStreamInfo info)
    {
        int width = alpha?.Width ?? frame.Width, height = alpha?.Height ?? frame.Height;
        if (width <= 0 || width > frame.Width || height <= 0 || height > frame.Height)
            throw new InvalidDataException("The opacity track exceeds the decoded picture.");
        ReadOnlySpan<byte> opacity = default;
        if (alpha != null)
        {
            opacity = alpha.GetOpacity(TimeSpan.FromSeconds(frame.Pts * info.TimeBase.ToDouble()));
            if (opacity.Length != 1 && opacity.Length != checked(width * height))
                throw new InvalidDataException("Invalid opacity plane size.");
            if (opacity is [0]) { Hide(); return; }
        }
        var (sx, sy) = frame.Format switch
        {
            CodecPixels.Yuv420P => (1, 1),
            CodecPixels.Yuv422P => (1, 0),
            CodecPixels.Yuv444P => (0, 0),
            _ => throw new NotSupportedException($"Unsupported video pixel format {frame.Format}.")
        };
        var matrix = frame.ColorMatrix == ColorMatrix.Unspecified ? info.ColorMatrix : frame.ColorMatrix;
        bool hd = matrix switch
        {
            ColorMatrix.Bt709 => true,
            ColorMatrix.Bt470BG or ColorMatrix.Smpte170M => false,
            ColorMatrix.Unspecified => frame.Height >= 720,
            _ => throw new NotSupportedException($"Unsupported video color matrix {matrix}.")
        };
        var range = frame.ColorRange == ColorRange.Unspecified ? info.ColorRange : frame.ColorRange;
        bool full = range == ColorRange.Full;
        int scale = full ? 256 : 298, black = full ? 0 : 16;
        var (rv, gu, gv, bu) = (full, hd) switch
        {
            (true, true) => (403, 48, 120, 475),
            (true, false) => (359, 88, 183, 454),
            (false, true) => (459, 55, 136, 541),
            _ => (409, 100, 208, 516)
        };
        if (image == null || width != image.Width || height != image.Height)
        {
            var buffer = new byte[checked(width * height * 4)];
            var replacement = graphics.CreateImage(width, height);
            var old = image;
            image = replacement;
            rgba = buffer;
            old?.Dispose();
        }

        int dest = 0;
        for (int y = 0; y < height; y++)
        {
            var luma = frame.GetRow(0, y);
            var cb = frame.GetRow(1, y >> sy);
            var cr = frame.GetRow(2, y >> sy);
            for (int x = 0; x < width; x++)
            {
                int light = (luma[x] - black) * scale + 128;
                int u = cb[x >> sx] - 128, v = cr[x >> sx] - 128;
                rgba[dest++] = (byte)Math.Clamp((light + rv * v) >> 8, 0, 255);
                rgba[dest++] = (byte)Math.Clamp((light - gu * u - gv * v) >> 8, 0, 255);
                rgba[dest++] = (byte)Math.Clamp((light + bu * u) >> 8, 0, 255);
                rgba[dest++] = 255;
            }
        }
        if (alpha != null && opacity is not [255])
        {
            for (int i = 0; i < rgba.Length; i += 4)
            {
                byte a = opacity.Length == 1 ? opacity[0] : opacity[i / 4];
                for (int c = 0; c < 3; c++) rgba[i + c] = (byte)((rgba[i + c] * a + 127) / 255);
                rgba[i + 3] = a;
            }
        }
        graphics.SetImageData(image, null, rgba);
        Frame = image;
    }

    public void Dispose()
    {
        Frame = null;
        using var track = alpha;
        using var texture = image;
        image = null;
        rgba = null;
    }
}
