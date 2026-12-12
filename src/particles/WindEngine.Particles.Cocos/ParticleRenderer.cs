using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
// Quad rotation follows Cocos2d-x 3.6 CCParticleSystemQuad.cpp.
// Copyright (c) 2008-2010 Ricardo Quesada; 2009 Leonardo Kasperavicius;
// 2010-2012 cocos2d-x.org; 2011 Zynga Inc.; 2013-2014 Chukong Technologies Inc.
// See licenses/Cocos2d-x for the original notices and MIT license.
using System.Numerics;
using System.Runtime.CompilerServices;

namespace WindEngine.Particles.Cocos
{
    public sealed class ParticleRenderer
    {
        private readonly RenderContext render;
        private InlineArray3<TriVertex>[] triangles = [];

        public ParticleRenderer(RenderContext render)
        {
            this.render = render ?? throw new ArgumentNullException(nameof(render));
        }

        /// <summary>Draw with a Cocos-world to WindEngine-screen transform (usually Y flip plus viewport translation).</summary>
        public void Draw(DrawingContext graphics, ParticleSystem system, Image texture, Matrix3x2 worldToScreen)
        {
            ArgumentNullException.ThrowIfNull(graphics);
            ArgumentNullException.ThrowIfNull(system);
            ArgumentNullException.ThrowIfNull(texture);
            if (!ReferenceEquals(graphics.Context, render)) { throw new InvalidOperationException("Particle renderer belongs to another render context."); }
            if (triangles.Length < system.Count * 2) { Array.Resize(ref triangles, system.Count * 2); }
            int count = 0;
            Matrix3x2 world = system.WorldTransform;
            DrawMode mode = system.Definition.BlendDestination switch
            {
                1 => DrawMode.Additive,
                772 => DrawMode.SourceAlphaDestinationAlpha,
                _ => DrawMode.Normal
            };
            for (int index = 0; index < system.Count; index++)
            {
                ParticleSnapshot p = system.GetParticle(index);
                uint color = PackColor(p.Color);
                if (p.Size <= 0 || ((color >> 24) == 0 && mode != DrawMode.SourceAlphaDestinationAlpha)) { continue; }
                // Even a transparent source scales the destination in this mode. Use a nonzero packed
                // color to bypass TriVertex's uniform-tint sentinel; premultiplication clears its RGB.
                if (color == 0) { color = 1; }
                float half = p.Size / 2;
                Matrix3x2 rotation = Matrix3x2.CreateRotation(-p.Rotation * (MathF.PI / 180));
                Matrix3x2 basis = rotation * world;
                TriVertex Vertex(float x, float y, float u, float v)
                {
                    System.Numerics.Vector2 position = System.Numerics.Vector2.Transform(System.Numerics.Vector2.TransformNormal(new(x, y), basis) + p.Position, worldToScreen);
                    return new(position.X, position.Y, u, v, color);
                }
                TriVertex bottomLeft = Vertex(-half, -half, 0, 1);
                TriVertex bottomRight = Vertex(half, -half, 1, 1);
                TriVertex topLeft = Vertex(-half, half, 0, 0);
                TriVertex topRight = Vertex(half, half, 1, 0);
                triangles[count][0] = bottomLeft; triangles[count][1] = bottomRight; triangles[count++][2] = topLeft;
                triangles[count][0] = bottomRight; triangles[count][1] = topRight; triangles[count++][2] = topLeft;
            }
            if (count == 0) { return; }
            graphics.DrawTrianglesTex(texture, triangles.AsSpan(0, count), count,
                Color.White, (int)mode, graphics.TransX, graphics.TransY, graphics.LinearBlend, null);
        }

        private static uint PackColor(Vector4 color)
        {
            static uint Byte(float value) => (uint)Math.Clamp((int)(value * 255), 0, 255);
            return Byte(color.W) << 24 | Byte(color.X) << 16 | Byte(color.Y) << 8 | Byte(color.Z);
        }
    }
}
