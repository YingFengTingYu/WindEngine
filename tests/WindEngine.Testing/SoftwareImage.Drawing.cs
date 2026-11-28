using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace WindEngine
{
    internal sealed partial class SoftwareImage
    {
        internal static bool SupportsDrawMode(int mode) => mode is (int)DrawMode.Normal or (int)DrawMode.Additive or (int)DrawMode.Multiply or (int)DrawMode.Screen or (int)DrawMode.SourceAlphaDestinationAlpha;
        public override void Clear(Color color)
        {
            Array.Fill(this.Bits, Pack(ToColor(color)));
            MarkBitsChanged();
        }

        internal void DrawMappedQuad(Image texture, RasterVertex a, RasterVertex b, RasterVertex c, RasterVertex d, int drawMode, bool blend, SoftwareEffectState effect = null)
        {
            if (!SupportsDrawMode(drawMode) || !a.IsFinite || !b.IsFinite || !c.IsFinite || !d.IsFinite)
            {
                return;
            }

            if (effect == null && a.Y == b.Y && c.Y == d.Y && a.X == c.X && b.X == d.X && a.UV.Y == b.UV.Y && c.UV.Y == d.UV.Y && a.UV.X == c.UV.X && b.UV.X == d.UV.X && a.Color == b.Color && a.Color == c.Color && a.Color == d.Color)
            {
                DrawAxisAlignedQuad(texture, a, b, c, drawMode, blend);
            }
            else
            {
                SoftwareImage source = texture == null ? null : RequireImage(texture);
                int[] samples = source?.Bits;
                if (ReferenceEquals(samples, this.Bits))
                {
                    samples = (int[])samples.Clone();
                }

                Rasterize(this, source, samples, a, b, c, drawMode, blend, effect);
                Rasterize(this, source, samples, b, d, c, drawMode, blend, effect);
            }

            MarkBitsChanged();
        }

        internal void DrawMappedTriangles(Image texture, ReadOnlySpan<RasterVertex> vertices, int drawMode, bool blend, SoftwareEffectState effect = null)
        {
            if (!SupportsDrawMode(drawMode))
            {
                return;
            }

            SoftwareImage source = texture == null ? null : RequireImage(texture);
            int[] samples = source?.Bits;
            if (ReferenceEquals(samples, this.Bits))
            {
                samples = (int[])samples.Clone();
            }

            for (int i = 0; i + 2 < vertices.Length; i += 3)
            {
                Rasterize(this, source, samples, vertices[i], vertices[i + 1], vertices[i + 2], drawMode, blend, effect);
            }

            MarkBitsChanged();
        }

        internal void DrawMappedLine(System.Numerics.Vector2 start, System.Numerics.Vector2 end, Color color, int mode, bool antiAlias)
        {
            if (!SupportsDrawMode(mode) || (antiAlias && mode != (int)DrawMode.Normal))
            {
                return;
            }

            System.Numerics.Vector2 delta = end - start;
            float lengthSquared = delta.LengthSquared();
            if (!float.IsFinite(lengthSquared))
            {
                return;
            }

            int left = (int)Math.Clamp(MathF.Floor(MathF.Min(start.X, end.X) - 1), 0, TextureWidth);
            int right = (int)Math.Clamp(MathF.Ceiling(MathF.Max(start.X, end.X) + 1), 0, TextureWidth);
            int top = (int)Math.Clamp(MathF.Floor(MathF.Min(start.Y, end.Y) - 1), 0, TextureHeight);
            int bottom = (int)Math.Clamp(MathF.Ceiling(MathF.Max(start.Y, end.Y) + 1), 0, TextureHeight);
            Vector4 source = ToColor(color);
            bool steep = Math.Abs(delta.Y) > Math.Abs(delta.X);
            float majorStart = steep ? start.Y : start.X;
            float minorStart = steep ? start.X : start.Y;
            float majorDelta = steep ? delta.Y : delta.X;
            float minorDelta = steep ? delta.X : delta.Y;
            int first = steep ? top : left;
            int last = steep ? bottom : right;
            for (int major = first; major < last; major++)
            {
                float along = majorDelta == 0 ? 0 : Math.Clamp((major - majorStart) / majorDelta, 0, 1);
                float minor = minorStart + along * minorDelta;
                int lower = Math.Max(steep ? left : top, (int)MathF.Floor(minor) - 1);
                int upper = Math.Min(steep ? right : bottom, (int)MathF.Floor(minor) + 3);
                for (int coordinate = lower; coordinate < upper; coordinate++)
                {
                    int x = steep ? coordinate : major;
                    int y = steep ? major : coordinate;
                    System.Numerics.Vector2 point = new(x, y);
                    float t = lengthSquared == 0 ? 0 : Math.Clamp(System.Numerics.Vector2.Dot(point - start, delta) / lengthSquared, 0, 1);
                    float distance = System.Numerics.Vector2.Distance(point, start + t * delta);
                    float coverage = antiAlias ? Math.Clamp(1 - distance, 0, 1) : distance <= 0.5f ? 1 : 0;
                    if (coverage > 0)
                    {
                        Blend(this.Bits, y * TextureWidth + x, source * coverage, mode, true);
                    }
                }
            }

            MarkBitsChanged();
        }

        private void DrawAxisAlignedQuad(Image texture, RasterVertex a, RasterVertex b, RasterVertex c, int drawMode, bool blend)
        {
            if (a.X == b.X || a.Y == c.Y)
            {
                return;
            }

            SoftwareImage target = this;
            int left = Math.Clamp((int)Math.Ceiling((Math.Min(a.X, b.X) - 128) / 256.0), 0, target.TextureWidth);
            int right = Math.Clamp((int)Math.Ceiling((Math.Max(a.X, b.X) - 128) / 256.0), 0, target.TextureWidth);
            int top = Math.Clamp((int)Math.Ceiling((Math.Min(a.Y, c.Y) - 128) / 256.0), 0, target.TextureHeight);
            int bottom = Math.Clamp((int)Math.Ceiling((Math.Max(a.Y, c.Y) - 128) / 256.0), 0, target.TextureHeight);
            if (left >= right || top >= bottom || (blend && a.Color == Vector4.Zero && drawMode != (int)DrawMode.SourceAlphaDestinationAlpha))
            {
                return;
            }

            if (texture == null && (!blend || (a.Color.W == 1 && drawMode == (int)DrawMode.Normal)))
            {
                int packed = Pack(a.Color);
                for (int y = top; y < bottom; y++)
                {
                    Array.Fill(target.Bits, packed, y * target.TextureWidth + left, right - left);
                }

                return;
            }

            SoftwareImage source = texture == null ? null : RequireImage(texture);
            int[] samples = source?.Bits;
            if (samples != null && ReferenceEquals(samples, target.Bits))
            {
                samples = (int[])samples.Clone();
            }

            double scaleX = (b.UV.X - a.UV.X) * 256.0 / (b.X - a.X);
            double scaleY = (c.UV.Y - a.UV.Y) * 256.0 / (c.Y - a.Y);
            uint packedTint = (uint)Pack(a.Color);
            int sourceWidth = source?.TextureWidth ?? 0;
            int sourceHeight = source?.TextureHeight ?? 0;
            double u = a.UV.X + (left * 256L + 128 - a.X) / 256.0 * scaleX;
            for (int y = top; y < bottom; y++)
            {
                double v = a.UV.Y + (y * 256L + 128 - a.Y) / 256.0 * scaleY;
                DrawSpan(target.Bits, y * target.TextureWidth + left, right - left, samples, sourceWidth, sourceHeight, u, v, scaleX, 0, packedTint, true, a.Color, Vector4.Zero, drawMode, blend);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint SamplePacked(int[] pixels, int width, int height, float u, float v)
        {
            float x = Math.Clamp(u - 0.5f, 0, width - 1);
            float y = Math.Clamp(v - 0.5f, 0, height - 1);
            int x0 = (int)x;
            int y0 = (int)y;
            int fx = (int)((x - x0) * 256 + 0.5f);
            int fy = (int)((y - y0) * 256 + 0.5f);
            uint top = (uint)pixels[y0 * width + x0];
            if (fx != 0)
            {
                top = LerpPacked(top, (uint)pixels[y0 * width + Math.Min(x0 + 1, width - 1)], fx);
            }

            if (fy == 0)
            {
                return top;
            }

            int nextRow = Math.Min(y0 + 1, height - 1) * width;
            uint bottom = (uint)pixels[nextRow + x0];
            if (fx != 0)
            {
                bottom = LerpPacked(bottom, (uint)pixels[nextRow + Math.Min(x0 + 1, width - 1)], fx);
            }

            return LerpPacked(top, bottom, fy);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint LerpPacked(uint a, uint b, int fraction)
        {
            uint f = (uint)fraction;
            uint inverse = 256 - f;
            uint rb = (((a & 0x00FF00FF) * inverse + (b & 0x00FF00FF) * f + 0x00800080) >> 8) & 0x00FF00FF;
            uint ag = (((((a >> 8) & 0x00FF00FF) * inverse + ((b >> 8) & 0x00FF00FF) * f + 0x00800080) >> 8) & 0x00FF00FF) << 8;
            return rb | ag;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Modulate(uint pixel, uint tint)
        {
            uint r = (((pixel >> 16) & 255) * ((tint >> 16) & 255) + 127) / 255;
            uint g = (((pixel >> 8) & 255) * ((tint >> 8) & 255) + 127) / 255;
            uint b = ((pixel & 255) * (tint & 255) + 127) / 255;
            uint a = ((pixel >> 24) * (tint >> 24) + 127) / 255;
            return a << 24 | r << 16 | g << 8 | b;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint BlendPacked(uint destination, uint source, int mode)
        {
            if (source == 0 && mode != (int)DrawMode.SourceAlphaDestinationAlpha)
            {
                return destination;
            }

            if (mode is (int)DrawMode.Multiply or (int)DrawMode.Screen or (int)DrawMode.SourceAlphaDestinationAlpha)
            {
                return (uint)Pack(BlendColor(Unpack((int)source), Unpack((int)destination), mode));
            }

            if (mode == (int)DrawMode.Additive)
            {
                return (destination & 0xFF000000) | SaturatedPair(source, destination) | ((SaturatedPair(source >> 8, destination >> 8) & 255) << 8);
            }

            uint inverse = 255 - (source >> 24);
            if (inverse == 0)
            {
                return source;
            }

            uint rb = ScalePair(destination, inverse);
            uint ag = ScalePair(destination >> 8, inverse);
            return SaturatedPair(source, rb) | (SaturatedPair(source >> 8, ag) << 8);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint ScalePair(uint color, uint scale)
        {
            uint value = (color & 0x00FF00FF) * scale + 0x00800080;
            return ((value + ((value >> 8) & 0x00FF00FF)) >> 8) & 0x00FF00FF;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint SaturatedPair(uint first, uint second)
        {
            uint sum = (first & 0x00FF00FF) + (second & 0x00FF00FF);
            uint overflow = sum & 0x01000100;
            return (sum | (overflow - (overflow >> 8))) & 0x00FF00FF;
        }

        private static void Rasterize(SoftwareImage target, SoftwareImage texture, int[] samples, RasterVertex a, RasterVertex b, RasterVertex c, int drawMode, bool blend, SoftwareEffectState effect = null)
        {
            if (!a.IsFinite || !b.IsFinite || !c.IsFinite)
            {
                return;
            }

            long area = Edge(a, b, c.X, c.Y);
            if (area == 0)
            {
                return;
            }

            if (area < 0)
            {
                (b, c) = (c, b);
                area = -area;
            }

            int width = target.TextureWidth;
            int height = target.TextureHeight;
            int top = Math.Clamp((int)Math.Ceiling((Math.Min(a.Y, Math.Min(b.Y, c.Y)) - 128) / 256.0), 0, height);
            int bottom = Math.Clamp((int)Math.Ceiling((Math.Max(a.Y, Math.Max(b.Y, c.Y)) - 128) / 256.0), 0, height);
            double factor = 256.0 / area;
            double ux = ((b.UV.X - a.UV.X) * (double)(c.Y - a.Y) - (c.UV.X - a.UV.X) * (double)(b.Y - a.Y)) * factor;
            double uy = ((c.UV.X - a.UV.X) * (double)(b.X - a.X) - (b.UV.X - a.UV.X) * (double)(c.X - a.X)) * factor;
            double vx = ((b.UV.Y - a.UV.Y) * (double)(c.Y - a.Y) - (c.UV.Y - a.UV.Y) * (double)(b.Y - a.Y)) * factor;
            double vy = ((c.UV.Y - a.UV.Y) * (double)(b.X - a.X) - (b.UV.Y - a.UV.Y) * (double)(c.X - a.X)) * factor;
            bool uniform = a.Color == b.Color && a.Color == c.Color;
            uint tint = (uint)Pack(a.Color);
            Vector4 colorDx = uniform ? Vector4.Zero : ((b.Color - a.Color) * (c.Y - a.Y) - (c.Color - a.Color) * (b.Y - a.Y)) * (float)factor;
            Vector4 colorDy = uniform ? Vector4.Zero : ((c.Color - a.Color) * (b.X - a.X) - (b.Color - a.Color) * (c.X - a.X)) * (float)factor;
            int sourceWidth = texture?.TextureWidth ?? 0;
            int sourceHeight = texture?.TextureHeight ?? 0;
            for (int y = top; y < bottom; y++)
            {
                int left = int.MaxValue;
                int right = int.MinValue;
                long sampleY = y * 256L + 128;
                IntersectEdge(a, b, sampleY, ref left, ref right);
                IntersectEdge(b, c, sampleY, ref left, ref right);
                IntersectEdge(c, a, sampleY, ref left, ref right);
                left = Math.Clamp(left, 0, width);
                right = Math.Clamp(right, 0, width);
                if (left >= right)
                {
                    continue;
                }

                double dx = (left * 256L + 128 - a.X) / 256.0;
                double dy = (sampleY - a.Y) / 256.0;
                double u = a.UV.X + ux * dx + uy * dy;
                double v = a.UV.Y + vx * dx + vy * dy;
                Vector4 color = uniform ? a.Color : a.Color + colorDx * (float)dx + colorDy * (float)dy;
                DrawSpan(target.Bits, y * width + left, right - left, samples, sourceWidth, sourceHeight, u, v, ux, vx, tint, uniform, color, colorDx, drawMode, blend, effect);
            }
        }

        // Both directions of a shared edge use the same rational expression. Ceil chooses
        // left-inclusive/right-exclusive pixel centers without per-pixel edge tests.
        private static void IntersectEdge(RasterVertex first, RasterVertex second, long y, ref int left, ref int right)
        {
            if (first.Y > second.Y)
            {
                (first, second) = (second, first);
            }

            if (y < first.Y || y >= second.Y)
            {
                return;
            }

            long dy = second.Y - first.Y;
            long numerator = (first.X - 128) * dy + (y - first.Y) * (second.X - first.X);
            long denominator = dy * 256;
            int x = (int)(numerator >= 0 ? (numerator + denominator - 1) / denominator : numerator / denominator);
            left = Math.Min(left, x);
            right = Math.Max(right, x);
        }

        private const long TexelOne = 1L << 32;
        private static void DrawSpan(int[] destination, int offset, int length, int[] source, int sourceWidth, int sourceHeight, double u, double v, double du, double dv, uint tint, bool uniform, Vector4 color, Vector4 colorStep, int mode, bool blend, SoftwareEffectState effect = null)
        {
            if (effect == null && uniform && tint == 0 && blend && mode != (int)DrawMode.SourceAlphaDestinationAlpha)
            {
                return;
            }

            if (effect == null && source == null && uniform && (!blend || ((tint >> 24) == 255 && mode == (int)DrawMode.Normal)))
            {
                Array.Fill(destination, (int)tint, offset, length);
                return;
            }

            if (effect == null && source == null && uniform)
            {
                for (int i = 0; i < length; i++)
                {
                    destination[offset + i] = (int)BlendPacked((uint)destination[offset + i], tint, mode);
                }

                return;
            }

            bool fixedCoordinates = effect == null && source != null && uniform && Math.Abs(u) + Math.Abs(du) * length < 100000000 && Math.Abs(v) + Math.Abs(dv) * length < 100000000;
            if (fixedCoordinates)
            {
                long uFixed = (long)Math.Round((u - 0.5) * TexelOne);
                long vFixed = (long)Math.Round((v - 0.5) * TexelOne);
                long uStep = (long)Math.Round(du * TexelOne);
                long vStep = (long)Math.Round(dv * TexelOne);
                long maxU = (sourceWidth - 1L) * TexelOne;
                long maxV = (sourceHeight - 1L) * TexelOne;
                bool direct = (uFixed & (TexelOne - 1)) == 0 && (vFixed & (TexelOne - 1)) == 0 && vStep == 0 && (uStep & (TexelOne - 1)) == 0 && vFixed >= 0 && vFixed <= maxV && Math.Min(uFixed, uFixed + uStep * (length - 1)) >= 0 && Math.Max(uFixed, uFixed + uStep * (length - 1)) <= maxU;
                if (direct)
                {
                    int index = (int)(vFixed >> 32) * sourceWidth + (int)(uFixed >> 32);
                    int step = (int)(uStep >> 32);
                    for (int i = 0; i < length; i++, index += step)
                    {
                        uint pixel = (uint)source[index];
                        if (pixel == 0 && blend)
                        {
                            continue;
                        }

                        if (tint != uint.MaxValue)
                        {
                            pixel = Modulate(pixel, tint);
                        }

                        destination[offset + i] = (int)(blend ? BlendPacked((uint)destination[offset + i], pixel, mode) : pixel);
                    }

                    return;
                }

                for (int i = 0; i < length; i++, uFixed += uStep, vFixed += vStep)
                {
                    uint pixel = SampleFixed(source, sourceWidth, sourceHeight, uFixed, vFixed, maxU, maxV);
                    if (pixel == 0 && blend)
                    {
                        continue;
                    }

                    if (tint != uint.MaxValue)
                    {
                        pixel = Modulate(pixel, tint);
                    }

                    destination[offset + i] = (int)(blend ? BlendPacked((uint)destination[offset + i], pixel, mode) : pixel);
                }

                return;
            }

            for (int i = 0; i < length; i++, u += du, v += dv, color += colorStep)
            {
                Vector4 texel = source == null ? Vector4.One : Sample(source, sourceWidth, sourceHeight, new System.Numerics.Vector2((float)u, (float)v));
                Vector4 pixel = effect == null ? color * texel : effect.Shade(texel, color);
                Blend(destination, offset + i, pixel, mode, blend);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint SampleFixed(int[] pixels, int width, int height, long u, long v, long maxU, long maxV)
        {
            u = Math.Clamp(u, 0, maxU);
            v = Math.Clamp(v, 0, maxV);
            int x = (int)(u >> 32);
            int y = (int)(v >> 32);
            int fx = (int)(((u & 0xFFFFFFFFL) + (1L << 23)) >> 24);
            int fy = (int)(((v & 0xFFFFFFFFL) + (1L << 23)) >> 24);
            int nextX = Math.Min(x + 1, width - 1);
            uint top = (uint)pixels[y * width + x];
            if (fx != 0)
            {
                top = LerpPacked(top, (uint)pixels[y * width + nextX], fx);
            }

            if (fy == 0)
            {
                return top;
            }

            int nextRow = Math.Min(y + 1, height - 1) * width;
            uint bottom = (uint)pixels[nextRow + x];
            if (fx != 0)
            {
                bottom = LerpPacked(bottom, (uint)pixels[nextRow + nextX], fx);
            }

            return LerpPacked(top, bottom, fy);
        }

        private static long Edge(RasterVertex a, RasterVertex b, long x, long y) => (b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X);
        private static bool TopLeft(RasterVertex a, RasterVertex b) => b.Y < a.Y || (b.Y == a.Y && b.X > a.X);
        private static Vector4 Sample(int[] pixels, int width, int height, System.Numerics.Vector2 uv)
        {
            float x = Math.Clamp(uv.X - 0.5f, 0, width - 1);
            float y = Math.Clamp(uv.Y - 0.5f, 0, height - 1);
            int x0 = (int)x;
            int y0 = (int)y;
            int x1 = Math.Min(x0 + 1, width - 1);
            int y1 = Math.Min(y0 + 1, height - 1);
            return Vector4.Lerp(Vector4.Lerp(Unpack(pixels[y0 * width + x0]), Unpack(pixels[y0 * width + x1]), x - x0), Vector4.Lerp(Unpack(pixels[y1 * width + x0]), Unpack(pixels[y1 * width + x1]), x - x0), y - y0);
        }

        private static void Blend(int[] pixels, int index, Vector4 source, int drawMode, bool blend)
        {
            if (blend)
            {
                source = BlendColor(source, Unpack(pixels[index]), drawMode);
            }

            pixels[index] = Pack(source);
        }

        private static Vector4 BlendColor(Vector4 source, Vector4 destination, int mode)
        {
            if (mode == (int)DrawMode.SourceAlphaDestinationAlpha)
            {
                source.W *= source.W;
                return source + destination * destination.W;
            }

            float inverseAlpha = 1 - Math.Clamp(source.W, 0, 1);
            float alpha = source.W + destination.W * inverseAlpha;
            if (mode == (int)DrawMode.Additive)
            {
                source.W = 0;
                return source + destination;
            }

            if (mode == (int)DrawMode.Multiply)
            {
                source = source * destination + destination * inverseAlpha;
            }
            else if (mode == (int)DrawMode.Screen)
            {
                source += destination * (Vector4.One - source);
            }
            else
            {
                source += destination * inverseAlpha;
            }

            source.W = alpha;
            return source;
        }

        internal static Vector4 ToColor(Color color)
        {
            float alpha = Math.Clamp(color.Alpha, 0, 255) / 255f;
            return new Vector4(Math.Clamp(color.Red, 0, 255) / 255f * alpha, Math.Clamp(color.Green, 0, 255) / 255f * alpha, Math.Clamp(color.Blue, 0, 255) / 255f * alpha, alpha);
        }

        private static Vector4 Unpack(int color)
        {
            uint value = (uint)color;
            return new Vector4((value >> 16) & 255, (value >> 8) & 255, value & 255, value >> 24) / 255f;
        }

        internal static int Pack(Vector4 color)
        {
            color = Vector4.Clamp(color, Vector4.Zero, Vector4.One) * 255 + new Vector4(0.5f);
            return (int)color.W << 24 | (int)color.X << 16 | (int)color.Y << 8 | (int)color.Z;
        }

        internal readonly struct RasterVertex
        {
            public readonly long X;
            public readonly long Y;
            public readonly System.Numerics.Vector2 UV;
            public readonly Vector4 Color;
            public readonly bool IsFinite;
            public RasterVertex(System.Numerics.Vector2 position, System.Numerics.Vector2 uv, Vector4 color)
            {
                this.IsFinite = float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(uv.X) && float.IsFinite(uv.Y) && Math.Abs(position.X) < 1000000 && Math.Abs(position.Y) < 1000000;
                this.X = this.IsFinite ? (long)Math.Round(position.X * 256.0) : 0;
                this.Y = this.IsFinite ? (long)Math.Round(position.Y * 256.0) : 0;
                this.UV = uv;
                this.Color = color;
            }
        }
    }
}
