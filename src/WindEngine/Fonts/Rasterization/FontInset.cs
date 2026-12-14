using System;
using System.Buffers;

namespace WindEngine.Fonts.Rasterization
{
    internal static class FontInset
    {
        // 读取带透明边距的字形覆盖率，原地写入预乘 Alpha 的中性光照。
        public static void RasterizeRim(Span<byte> pixels, int width, int height, float edgeWidth)
        {
            int count = width * height;
            float[] buffer = ArrayPool<float>.Shared.Rent(count * 3);
            try
            {
                Span<float> toInside = buffer.AsSpan(0, count);
                Span<float> toOutside = buffer.AsSpan(count, count);
                Span<float> distance = buffer.AsSpan(count * 2, count);
                bool hasContour = false;
                for (int i = 0; i < count; i++)
                {
                    bool inside = pixels[i * 4 + 3] >= 128;
                    hasContour |= inside;
                    toInside[i] = inside ? 0f : float.PositiveInfinity;
                    toOutside[i] = inside ? float.PositiveInfinity : 0f;
                }

                if (!hasContour)
                {
                    pixels.Clear();
                    return;
                }

                DistanceTransform(toInside, width, height);
                DistanceTransform(toOutside, width, height);
                for (int i = 0; i < count; i++)
                {
                    distance[i] = pixels[i * 4 + 3] switch
                    {
                        0 => MathF.Sqrt(toInside[i]) - 0.5f,
                        255 => 0.5f - MathF.Sqrt(toOutside[i]),
                        byte coverage => 0.5f - coverage / 255f
                    };
                }

                // 只平滑用于求法线的距离场，保留原轮廓与边缘宽度。
                SmoothField(distance, toInside, width, height, 1);
                SmoothField(toInside, toOutside, height, width, width);
                pixels.Clear();
                for (int y = 1; y < height - 1; y++)
                {
                    for (int x = 1; x < width - 1; x++)
                    {
                        int i = y * width + x;
                        float d = distance[i];
                        if (MathF.Abs(d) > edgeWidth + 1f)
                        {
                            continue;
                        }

                        float nx = toOutside[i + 1] - toOutside[i - 1];
                        float ny = toOutside[i + width] - toOutside[i - width];
                        float length = MathF.Sqrt(nx * nx + ny * ny);
                        float direction = length > 1e-6f ? -(nx + ny) / (length * 1.41421356f) : 0f;
                        // 左上缘较暗，右下缘较亮。字面会在光照层上方另行绘制。
                        float ambient = RimCoverage(d, edgeWidth * 0.4f) * 0.08f;
                        float highlight = RimCoverage(d, edgeWidth * 0.7f) * MathF.Max(0f, -direction) * 0.12f;
                        float shadow = RimCoverage(d, edgeWidth) * MathF.Max(0f, direction) * 0.55f;
                        int pixel = i * 4;
                        pixels[pixel] = pixels[pixel + 1] = pixels[pixel + 2] = (byte)MathF.Round(255f * highlight * (1f - shadow));
                        pixels[pixel + 3] = (byte)MathF.Round(255f * (1f - (1f - ambient) * (1f - highlight) * (1f - shadow)));
                    }
                }
            }
            finally
            {
                ArrayPool<float>.Shared.Return(buffer);
            }
        }

        private static float RimCoverage(float distance, float width)
        {
            float t = Math.Clamp((distance - width + 0.75f) / 1.5f, 0f, 1f);
            return 1f - t * t * (3f - 2f * t);
        }

        private static void DistanceTransform(Span<float> grid, int width, int height)
        {
            int size = Math.Max(width, height);
            Span<float> values = stackalloc float[size];
            Span<int> sites = stackalloc int[size];
            Span<float> cuts = stackalloc float[size + 1];
            for (int y = 0; y < height; y++)
            {
                TransformLine(grid[(y * width)..], width, 1, values, sites, cuts);
            }

            for (int x = 0; x < width; x++)
            {
                TransformLine(grid[x..], height, width, values, sites, cuts);
            }
        }

        // 用抛物线下包络在线性时间内求每行或每列的欧氏距离平方。
        private static void TransformLine(Span<float> grid, int size, int stride, Span<float> values, Span<int> sites, Span<float> cuts)
        {
            int last = -1;
            for (int q = 0; q < size; q++)
            {
                float value = grid[q * stride];
                if (float.IsPositiveInfinity(value))
                {
                    continue;
                }

                values[q] = value;
                float intersection = float.NegativeInfinity;
                while (last >= 0)
                {
                    int p = sites[last];
                    intersection = (value + q * q - values[p] - p * p) / (2f * (q - p));
                    if (intersection > cuts[last])
                    {
                        break;
                    }

                    last--;
                }

                last++;
                sites[last] = q;
                cuts[last] = last == 0 ? float.NegativeInfinity : intersection;
                cuts[last + 1] = float.PositiveInfinity;
            }

            if (last < 0)
            {
                return;
            }

            int current = 0;
            for (int q = 0; q < size; q++)
            {
                while (cuts[current + 1] < q)
                {
                    current++;
                }

                int site = sites[current];
                int delta = q - site;
                grid[q * stride] = delta * delta + values[site];
            }
        }

        private static void SmoothField(ReadOnlySpan<float> input, Span<float> output, int length, int lines, int stride)
        {
            int lineStride = stride == 1 ? length : 1;
            for (int line = 0; line < lines; line++)
            {
                int start = line * lineStride;
                for (int q = 0; q < length; q++)
                {
                    int i = start + q * stride;
                    float previous = BclCompat.ReadAt(input,q == 0 ? i : i - stride);
                    float next = BclCompat.ReadAt(input,q == length - 1 ? i : i + stride);
                    output[i] = (previous + BclCompat.ReadAt(input,i) * 2f + next) * 0.25f;
                }
            }
        }
    }
}
