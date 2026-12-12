using WindEngine.Graphics.Rendering;
using System.Numerics;

namespace WindEngine.Build;

public sealed record StaticModelSource(ModelSourceMaterial[] Materials, ModelSourcePrimitive[] Primitives, ModelSourceInstance[] Instances);
public sealed record ModelSourceMaterial(string TextureId, Vector4 Tint, float AlphaCutoff = 0);
public sealed record ModelSourcePrimitive(MeshVertex3D[] Vertices, uint[] Indices, int Material);
public sealed record ModelSourceInstance(string Name, int Primitive, Matrix4x4 WorldTransform);
