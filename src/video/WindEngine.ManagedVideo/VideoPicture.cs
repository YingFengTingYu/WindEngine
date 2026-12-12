using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using ManagedCodecs;
using CodecPixels = ManagedCodecs.PixelFormat;

namespace WindEngine;

internal sealed class VideoPicture(IGraphicsDriver graphics) : IDisposable
{
    private DeviceImage image;
    private byte[] rgba;
    internal Image Frame { get; private set; }
    internal void Hide() => Frame = null;

    internal void Present(VideoFrame frame, VideoStreamInfo info)
    {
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
        if (image == null || frame.Width != image.Width || frame.Height != image.Height)
        {
            var buffer = new byte[checked(frame.Width * frame.Height * 4)];
            var replacement = graphics.CreateImage(frame.Width, frame.Height);
            image?.Dispose();
            rgba = buffer;
            image = replacement;
        }

        int dest = 0;
        for (int y = 0; y < frame.Height; y++)
        {
            var luma = frame.GetRow(0, y);
            var cb = frame.GetRow(1, y >> sy);
            var cr = frame.GetRow(2, y >> sy);
            for (int x = 0; x < frame.Width; x++)
            {
                int light = (luma[x] - black) * scale + 128;
                int u = cb[x >> sx] - 128, v = cr[x >> sx] - 128;
                rgba[dest++] = (byte)Math.Clamp((light + rv * v) >> 8, 0, 255);
                rgba[dest++] = (byte)Math.Clamp((light - gu * u - gv * v) >> 8, 0, 255);
                rgba[dest++] = (byte)Math.Clamp((light + bu * u) >> 8, 0, 255);
                rgba[dest++] = 255;
            }
        }
        graphics.SetImageData(image, null, rgba);
        Frame = image;
    }

    public void Dispose()
    {
        Frame = null;
        image?.Dispose();
        image = null;
        rgba = null;
    }
}
