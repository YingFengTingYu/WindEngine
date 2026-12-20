using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework.Graphics;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using Matrix = System.Numerics.Matrix4x4;
using Tint4 = System.Numerics.Vector4;

namespace WindEngine.Graphics.Xna
{
    using Xna = Microsoft.Xna.Framework;

    public sealed partial class XnaGraphicsDriver : IDynamicMeshDevice
    {
        private readonly HashSet<Mesh> meshes = new();
        private AlphaTestEffect meshEffect;
        private BasicEffect meshAlpha;
        private readonly DepthStencilState equalDepth = new()
        {
            DepthBufferEnable = true, DepthBufferWriteEnable = false, DepthBufferFunction = CompareFunction.Equal
        };
        private readonly BlendState writeAlpha = Channels(Blend.One, Blend.Zero, ColorWriteChannels.Alpha);

        private sealed class Mesh : IStaticMesh
        {
            internal readonly XnaGraphicsDriver Owner;
            internal readonly List<Part> Parts = new();
            internal GraphicsMemory.BufferAllocation Allocation;

            internal readonly int VertexCount;
            internal readonly bool Dynamic;

            internal Mesh(XnaGraphicsDriver owner, int count, bool dynamic)
            {
                Owner = owner;
                VertexCount = count;
                Dynamic = dynamic;
            }

            public void Dispose()
            {
                if (!Owner.meshes.Remove(this)) return;
                Allocation.Release();
                foreach (var part in Parts) part.Dispose();
                Parts.Clear();
            }
        }

        private sealed class Part : IDisposable
        {
            internal VertexBuffer Buffer;
            internal IndexBuffer Indices;
            private readonly VertexPositionColorTexture[] original;
            private readonly int[] sourceIndices;
            private Xna.Vector4 region;
            private bool premultiply;
            private float alpha = -1;

            internal void Update(ReadOnlySpan<MeshVertex3D> vertices)
            {
                CopyVertices(vertices, sourceIndices);
                alpha = -1;
            }

            private void CopyVertices(ReadOnlySpan<MeshVertex3D> vertices, IList<int> mapping)
            {
                for (int i = 0; i < original.Length; i++)
                {
                    var v = vertices[mapping[i]];
                    original[i] = new VertexPositionColorTexture(
                        new Xna.Vector3(v.Position.X, v.Position.Y, v.Position.Z),
                        new Xna.Color(v.Color.X, v.Color.Y, v.Color.Z, v.Color.W),
                        new Xna.Vector2(v.TexCoord.X, v.TexCoord.Y));
                }
            }

            internal Part(GraphicsDevice device, ReadOnlySpan<MeshVertex3D> vertices,
                List<int> mapping, ushort[] indices, bool dynamic)
            {
                if (dynamic) sourceIndices = mapping.ToArray();
                original = new VertexPositionColorTexture[mapping.Count];
                CopyVertices(vertices, mapping);
                try
                {
                    Indices = new IndexBuffer(device, IndexElementSize.SixteenBits, indices.Length, BufferUsage.WriteOnly);
                    Indices.SetData(indices);
                    Buffer = dynamic
                        ? new DynamicVertexBuffer(device, typeof(VertexPositionColorTexture), original.Length, BufferUsage.WriteOnly)
                        : new VertexBuffer(device, typeof(VertexPositionColorTexture), original.Length, BufferUsage.WriteOnly);
                    Prepare(new Xna.Vector4(0, 0, 1, 1), 1, false);
                }
                catch { Dispose(); throw; }
            }

            // Reach has no programmable UV transform. Reuse the upload across instances and frames.
            internal void Prepare(Xna.Vector4 uv, float opacity, bool blend)
            {
                if (region == uv && alpha == opacity && premultiply == blend) return;
                var data = original;
                if (uv != new Xna.Vector4(0, 0, 1, 1) || opacity != 1 || blend)
                {
                    data = new VertexPositionColorTexture[original.Length];
                    for (int i = 0; i < data.Length; i++)
                    {
                        var v = original[i];
                        var c = v.Color;
                        float a = c.A / 255f * opacity;
                        float scale = (blend ? a : 1) / 255f;
                        v.Color = new Xna.Color(c.R * scale, c.G * scale, c.B * scale, a);
                        var p = v.TextureCoordinate;
                        v.TextureCoordinate = new Xna.Vector2(uv.X + uv.Z * p.X, uv.Y + uv.W * p.Y);
                        data[i] = v;
                    }
                }
                if (Buffer is DynamicVertexBuffer dynamic)
                    dynamic.SetData(data, 0, data.Length, SetDataOptions.Discard);
                else Buffer.SetData(data);
                region = uv;
                alpha = opacity;
                premultiply = blend;
            }

            public void Dispose()
            {
                Buffer?.Dispose();
                Indices?.Dispose();
            }
        }

        private void CheckMeshThread()
        {
            if (disposed) throw new ObjectDisposedException(nameof(XnaGraphicsDriver));
            if (!host.IsRenderThread) throw new InvalidOperationException("Use the XNA game thread for mesh operations.");
        }

        private Mesh GetMesh(IStaticMesh mesh)
        {
            CheckMeshThread();
            if (mesh is not Mesh result || result.Owner != this)
                throw new ArgumentException("Mesh belongs to another graphics device.", nameof(mesh));
            if (!meshes.Contains(result)) throw new ObjectDisposedException(nameof(mesh));
            return result;
        }

        public override IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices) =>
            CreateGeometry(vertices, indices, false);

        public IStaticMesh CreateDynamicMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices) =>
            CreateGeometry(vertices, indices, true);

        public void UpdateMeshVertices(IStaticMesh mesh, ReadOnlySpan<MeshVertex3D> vertices)
        {
            var geometry = GetMesh(mesh);
            if (!geometry.Dynamic) throw new ArgumentException("Expected a dynamic mesh.", nameof(mesh));
            if (vertices.Length != geometry.VertexCount) throw new ArgumentException("Vertex count changed.", nameof(vertices));
            foreach (var part in geometry.Parts) part.Update(vertices);
        }

        private IStaticMesh CreateGeometry(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices, bool dynamic)
        {
            CheckMeshThread();
            MeshVertex3D.Validate(vertices, indices);
            var mesh = new Mesh(this, vertices.Length, dynamic);
            meshes.Add(mesh);
            long bytes = 0;
            try
            {
                // Remap complete triangles into local 16-bit indices without truncating large meshes.
                int offset = 0;
                while (offset < indices.Length)
                {
                    int length = Math.Min(65535, indices.Length - offset);
                    var local = new ushort[length];
                    var map = new Dictionary<int, ushort>();
                    var mapping = new List<int>();
                    for (int i = 0; i < length; i++)
                    {
                        int index = (int)indices[offset++];
                        if (!map.TryGetValue(index, out ushort slot))
                        {
                            slot = (ushort)mapping.Count;
                            map.Add(index, slot);
                            mapping.Add(index);
                        }
                        local[i] = slot;
                    }
                    mesh.Parts.Add(new Part(graphics, vertices, mapping, local, dynamic));
                    bytes += (long)mapping.Count * 24 + (long)length * sizeof(ushort);
                }
                mesh.Allocation = new GraphicsMemory.BufferAllocation(RenderDevice.Memory, bytes);
                return mesh;
            }
            catch { mesh.Dispose(); throw; }
        }

        public override void ClearDepth(float depth = 1)
        {
            CheckMeshThread();
            if (!(depth >= 0 && depth <= 1)) throw new ArgumentOutOfRangeException(nameof(depth));
            FlushDraws();
            graphics.RasterizerState = RasterizerState.CullNone;
            graphics.Clear(ClearOptions.DepthBuffer, Xna.Color.Transparent, depth, 0);
        }

        public override void DrawMesh(IStaticMesh mesh, Matrix worldViewProjection, Image? texture,
            Tint4 tint, float alphaCutoff = 0)
        {
            var geometry = GetMesh(mesh);
            if (!MeshMaterial3D.IsValidThreshold(alphaCutoff)) throw new ArgumentOutOfRangeException(nameof(alphaCutoff));
            ((Device)RenderDevice).CheckSample(texture);
            var source = TextureOf(texture ?? Context.WhiteImage);
            var uv = texture == null ? new Xna.Vector4(0, 0, 1, 1) : new Xna.Vector4(
                (float)texture.TextureX / source.Width, (float)texture.TextureY / source.Height,
                texture.Width * texture.InvScale / source.Width, texture.Height * texture.InvScale / source.Height);
            bool blend = alphaCutoff == MeshMaterial3D.Blended;
            var m = worldViewProjection;
            var matrix = new Xna.Matrix(m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24,
                m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44);
            FlushDraws();
            meshEffect ??= new AlphaTestEffect(graphics) { VertexColorEnabled = true, AlphaFunction = CompareFunction.GreaterEqual };
            meshEffect.Projection = matrix;
            meshEffect.Texture = source;
            meshEffect.DiffuseColor = new Xna.Vector3(tint.X, tint.Y, tint.Z);
            meshEffect.ReferenceAlpha = blend ? 0 : (int)Math.Ceiling(alphaCutoff * 255);
            graphics.RasterizerState = RasterizerState.CullNone;
            graphics.SamplerStates[0] = PowerOfTwo(source.Width) && PowerOfTwo(source.Height) &&
                uv == new Xna.Vector4(0, 0, 1, 1) ? SamplerState.LinearWrap : SamplerState.LinearClamp;
            try
            {
                foreach (var part in geometry.Parts)
                {
                    part.Prepare(uv, tint.W, blend);
                    graphics.SetVertexBuffer(part.Buffer);
                    graphics.Indices = part.Indices;
                    graphics.DepthStencilState = blend ? DepthStencilState.DepthRead : DepthStencilState.Default;
                    graphics.BlendState = blend ? BlendState.AlphaBlend : BlendState.Opaque;
                    meshEffect.CurrentTechnique.Passes[0].Apply();
                    DrawPart(part);
                    if (!blend)
                    {
                        // Opaque and cutout materials output alpha one, including translucent source texels.
                        meshAlpha ??= new BasicEffect(graphics);
                        meshAlpha.Projection = matrix;
                        graphics.DepthStencilState = equalDepth;
                        graphics.BlendState = writeAlpha;
                        meshAlpha.CurrentTechnique.Passes[0].Apply();
                        DrawPart(part);
                    }
                }
            }
            finally
            {
                graphics.SetVertexBuffer(null);
                graphics.Indices = null;
            }
        }

        private void DrawPart(Part part) => graphics.DrawIndexedPrimitives(PrimitiveType.TriangleList,
            0, 0, part.Buffer.VertexCount, 0, part.Indices.IndexCount / 3);

        private void ReleaseMeshes()
        {
            foreach (var mesh in new List<Mesh>(meshes)) mesh.Dispose();
            meshEffect?.Dispose();
            meshAlpha?.Dispose();
            equalDepth.Dispose();
            writeAlpha.Dispose();
        }
    }
}
