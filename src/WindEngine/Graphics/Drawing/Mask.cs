using WindEngine.Animation;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using Vec2 = System.Numerics.Vector2;

namespace WindEngine.Graphics.Drawing
{
    // Non-overlapping, y-sorted trapezoids. Infinite edges describe the exterior of an inverted mask.
    internal readonly record struct MaskBand(float Top, float Bottom, float Left, float Right, float EndLeft, float EndRight)
    {
        internal static MaskBand Box(float x0, float y0, float x1, float y1) => new(y0, y1, x0, x1, x0, x1);
        internal double X(double y, bool right)
        {
            double a = right ? Right : Left, b = right ? EndRight : EndLeft;
            return a == b ? a : a + (b - a) * ((y - Top) / ((double)Bottom - Top));
        }
    }

    /// <summary>Reusable immutable logical-space shape or snapshot of image alpha. Polygon fill uses even-odd parity.</summary>
    public sealed class Mask
    {
        internal sealed class Bitmap(byte[] alpha, int width, int height, FRect bounds)
        {
            internal readonly byte[] Alpha = alpha;
            internal readonly int Width = width, Height = height;
            internal readonly FRect Bounds = bounds;
            internal readonly int[] NextRow = GroupRows(alpha, width, height);

            // A horizontal gradient, solid area or repeated pixel-art row needs only one
            // band regardless of how many scanlines it spans.
            private static int[] GroupRows(byte[] data, int width, int height)
            {
                int[] next = new int[height];
                for (int i = height - 1; i >= 0; i--)
                {
                    next[i] = i + 1 < height && data.AsSpan(i * width, width).SequenceEqual(data.AsSpan((i + 1) * width, width))
                        ? next[i + 1] : i + 1;
                }
                return next;
            }
        }
        internal MaskBand[] Bands { get; }
        internal Bitmap? Pixels { get; }
        internal bool Inverse { get; }

        private Mask(MaskBand[] bands, Bitmap? pixels = null, bool inverse = false)
        {
            Bands = bands;
            Pixels = pixels;
            Inverse = inverse;
        }

        private static void Check(FRect bounds)
        {
            if (!(bounds.Width > 0 && bounds.Height > 0) ||
                !float.IsFinite((float)bounds.X) || !float.IsFinite((float)bounds.Y) ||
                !float.IsFinite((float)(bounds.X + bounds.Width)) || !float.IsFinite((float)(bounds.Y + bounds.Height)))
                throw new ArgumentOutOfRangeException(nameof(bounds));
        }

        public static Mask Rectangle(FRect bounds)
        {
            Check(bounds);
            return new([MaskBand.Box((float)bounds.X, (float)bounds.Y,
                (float)(bounds.X + bounds.Width), (float)(bounds.Y + bounds.Height))]);
        }

        public static Mask Circle(float x, float y, float radius) =>
            Ellipse(new FRect(x - radius, y - radius, radius * 2, radius * 2));

        public static Mask Ellipse(FRect bounds)
        {
            Check(bounds);
            return Rounded(bounds, (float)(bounds.Width / 2), (float)(bounds.Height / 2));
        }

        public static Mask RoundedRectangle(FRect bounds, float radius)
        {
            Check(bounds);
            if (!float.IsFinite(radius) || radius < 0) throw new ArgumentOutOfRangeException(nameof(radius));
            if (radius == 0) return Rectangle(bounds);
            radius = Math.Min(radius, (float)(Math.Min(bounds.Width, bounds.Height) / 2));
            return Rounded(bounds, radius, radius);
        }

        private static Mask Rounded(FRect bounds, float rx, float ry)
        {
            float x0 = (float)bounds.X, x1 = (float)(bounds.X + bounds.Width);
            float y0 = (float)bounds.Y, y1 = (float)(bounds.Y + bounds.Height);
            int n = (int)Math.Clamp(MathF.Ceiling(2 * MathF.Sqrt(Math.Max(rx, ry))), 4, 256);
            MaskBand[] bands = new MaskBand[2 * n + 1];
            float lastX = rx, lastY = 0;
            for (int i = 1; i <= n; i++)
            {
                float angle = i * (.5f * MathF.PI / n);
                float x = i == n ? 0 : rx * (1 - MathF.Sin(angle));
                float y = i == n ? ry : ry * (1 - MathF.Cos(angle));
                bands[i - 1] = new(y0 + lastY, y0 + y, x0 + lastX, x1 - lastX, x0 + x, x1 - x);
                bands[^i] = new(y1 - y, y1 - lastY, x0 + x, x1 - x, x0 + lastX, x1 - lastX);
                lastX = x;
                lastY = y;
            }
            bands[n] = MaskBand.Box(x0, y0 + ry, x1, y1 - ry);
            return new(bands);
        }

        public static Mask Polygon(ReadOnlySpan<Vec2> points)
        {
            if (points.Length < 3) throw new ArgumentException("A mask requires three points.", nameof(points));
            foreach (Vec2 p in BclCompat.ReadOnlyItems(points))
            {
                if (!float.IsFinite(p.X) || !float.IsFinite(p.Y)) throw new ArgumentOutOfRangeException(nameof(points));
            }
            List<MaskBand> bands = new();
            PolygonTessellator.TessellateBands(points, static p => new FPoint(p.X, p.Y), bands, static (output, pair) =>
            {
                TriVertex a = pair[0][0], b = pair[0][1], c = pair[0][2], d = pair[1][1];
                if (c.Y > a.Y) output.Add(new(a.Y, c.Y, a.X, b.X, c.X, d.X));
            });
            return new(bands.ToArray());
        }

        /// <summary>Snapshots the flattened contour. The last point is connected to the first.</summary>
        public static Mask Path(Path2D path)
        {
            BclCompat.ThrowIfNull(path);
            return Polygon(path.Flatten());
        }

        /// <summary>Copies top-down alpha bytes. Each texel covers one cell of the destination rectangle.</summary>
        public static Mask Alpha(ReadOnlySpan<byte> alpha, int width, int height, FRect bounds)
        {
            Check(bounds);
            if (width <= 0 || height <= 0 || alpha.Length != (long)width * height)
                throw new ArgumentException("Expected one alpha byte per pixel.", nameof(alpha));
            return new([], new Bitmap(alpha.ToArray(), width, height, bounds));
        }

        /// <summary>Reads the source once, including atlas views. Device images may require synchronous readback.</summary>
        public static Mask Image(Image image, FRect bounds)
        {
            BclCompat.ThrowIfNull(image);
            BclCompat.ThrowIfDisposed(image.IsDisposed, image);
            Check(bounds);
            int width = image.PixelWidth, height = image.PixelHeight;
            byte[] alpha = new byte[checked(width * height)];
            Image source = image.GetRenderSource();
            if (source is MemoryImage memory)
            {
                ReadOnlySpan<int> pixels = memory.Pixels;
                Rect region = image.TextureRegion;
                for (int y = 0; y < height; y++)
                {
                    int row = (region.Y + y) * memory.PixelWidth + region.X;
                    for (int x = 0; x < width; x++)
                        alpha[y * width + x] = (byte)(BclCompat.ReadAt(pixels, row + x) >> 24);
                }
            }
            else if (source is DeviceImage device)
            {
                int[] pixels = new int[alpha.Length];
                device.GraphicsDriver.GetImageData(image, pixels);
                for (int i = 0; i < alpha.Length; i++) alpha[i] = (byte)(pixels[i] >> 24);
            }
            else throw new NotSupportedException("The image has no readable pixel source.");
            return new([], new Bitmap(alpha, width, height, bounds));
        }

        /// <summary>Returns the complement, including the area outside the original bounds.</summary>
        public Mask Inverted()
        {
            if (Pixels != null) return new([], Pixels, !Inverse);
            List<MaskBand> result = new();
            const float min = float.NegativeInfinity, max = float.PositiveInfinity;
            float y = min;
            int i = 0;
            while (i < Bands.Length)
            {
                MaskBand row = Bands[i];
                if (row.Top > y) result.Add(MaskBand.Box(min, y, max, row.Top));
                float x = min, endX = min;
                do
                {
                    MaskBand span = Bands[i++];
                    if (span.Left > x || span.EndLeft > endX)
                        result.Add(new(span.Top, span.Bottom, x, span.Left, endX, span.EndLeft));
                    x = span.Right;
                    endX = span.EndRight;
                } while (i < Bands.Length && Bands[i].Top == row.Top && Bands[i].Bottom == row.Bottom);
                if (x < max || endX < max) result.Add(new(row.Top, row.Bottom, x, max, endX, max));
                y = row.Bottom;
            }
            if (y < max) result.Add(MaskBand.Box(min, y, max, max));
            return new(result.ToArray());
        }

        internal int FirstBand(float y)
        {
            int lo = 0, hi = Bands.Length;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (Bands[mid].Bottom <= y) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }

        public byte GetAlpha(float x, float y)
        {
            if (!float.IsFinite(x) || !float.IsFinite(y)) return 0;
            if (Pixels is { } image)
            {
                FRect r = image.Bounds;
                double u = (x - r.X) / r.Width, v = (y - r.Y) / r.Height;
                int a = u >= 0 && u < 1 && v >= 0 && v < 1 ?
                    image.Alpha[(int)(v * image.Height) * image.Width + (int)(u * image.Width)] : 0;
                return (byte)(Inverse ? 255 - a : a);
            }
            for (int i = FirstBand(y); i < Bands.Length && Bands[i].Top <= y; i++)
            {
                MaskBand b = Bands[i];
                if (x >= b.X(y, false) && x < b.X(y, true)) return 255;
            }
            return 0;
        }
    }
}
