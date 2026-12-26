using System;

namespace WindEngine.Graphics.Geometry
{
    /// <summary>Clips logical-space geometry before the render target's global transform.</summary>
    public static class GeometryClipper
    {
        public const int MaxTriangleVertices = 7;
        internal const int InvalidOutcode = 15;

        public static int GetOutcode(float x, float y, FRect clip)
        {
            if (!float.IsFinite(x) || !float.IsFinite(y))
            {
                return InvalidOutcode;
            }

            return (x < clip.X ? 1 : 0) | (x > clip.X + clip.Width ? 2 : 0) | (y < clip.Y ? 4 : 0) | (y > clip.Y + clip.Height ? 8 : 0);
        }

        // Output preserves winding. A triangle intersected with a rectangle has at most seven vertices.
        public static int ClipTriangle(ReadOnlySpan<TriVertex> triangle, FRect clip, Span<TriVertex> output)
        {
            if (clip.IsEmpty())
            {
                return 0;
            }

            Span<TriVertex> first = stackalloc TriVertex[8];
            Span<TriVertex> second = stackalloc TriVertex[8];
            triangle[..3].CopyTo(first);
            int count = 3;
            for (int edge = 0; edge < 4 && count >= 3; edge++)
            {
                double boundary = edge switch
                {
                    0 => clip.X,
                    1 => clip.X + clip.Width,
                    2 => clip.Y,
                    _ => clip.Y + clip.Height
                };
                int nextCount = 0;
                TriVertex previous = first[count - 1];
                double previousDistance = Distance(previous, edge, boundary);
                for (int i = 0; i < count; i++)
                {
                    TriVertex current = first[i];
                    double distance = Distance(current, edge, boundary);
                    if (distance != 0 && previousDistance != 0 && (distance < 0) != (previousDistance < 0))
                    {
                        double t = previousDistance / (previousDistance - distance);
                        TriVertex intersection = Interpolate(previous, current, t);
                        if (edge < 2)
                        {
                            intersection.X = (float)boundary;
                        }
                        else
                        {
                            intersection.Y = (float)boundary;
                        }

                        second[nextCount++] = intersection;
                    }

                    if (distance >= 0)
                    {
                        second[nextCount++] = current;
                    }

                    previous = current;
                    previousDistance = distance;
                }

                Span<TriVertex> swap = first;
                first = second;
                second = swap;
                count = nextCount;
            }

            if (count < 3)
            {
                return 0;
            }

            first[..count].CopyTo(output);
            return count;
        }

        private static double Distance(TriVertex vertex, int edge, double boundary)
        {
            return edge switch
            {
                0 => vertex.X - boundary,
                1 => boundary - vertex.X,
                2 => vertex.Y - boundary,
                _ => boundary - vertex.Y
            };
        }

        internal static TriVertex Interpolate(TriVertex a, TriVertex b, double t)
        {
            uint color = a.Color;
            if (a.Color != b.Color)
            {
                double alphaA = a.Color >> 24;
                double alphaB = b.Color >> 24;
                double alpha = alphaA + (alphaB - alphaA) * t;
                color = (uint)Math.Clamp(Math.Round(alpha), 0, 255) << 24;
                // Backends premultiply vertex RGB. Interpolate in that space, then encode ARGB again.
                for (int shift = 0; shift < 24; shift += 8)
                {
                    double channelA = ((a.Color >> shift) & 255) * alphaA;
                    double channelB = ((b.Color >> shift) & 255) * alphaB;
                    double channel = alpha > 0 ? (channelA + (channelB - channelA) * t) / alpha : 0;
                    color |= (uint)Math.Clamp(Math.Round(channel), 0, 255) << shift;
                }

                // TriVertex reserves zero for the draw-call color. Transparent black must remain explicit.
                if (color == 0)
                {
                    color = 1;
                }
            }

            return new TriVertex((float)(a.X + (b.X - (double)a.X) * t), (float)(a.Y + (b.Y - (double)a.Y) * t), (float)(a.U + (b.U - (double)a.U) * t), (float)(a.V + (b.V - (double)a.V) * t), color);
        }
    }
}
