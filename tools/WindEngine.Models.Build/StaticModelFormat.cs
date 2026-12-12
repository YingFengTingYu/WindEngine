using System.Numerics;
using System.Text;
using WindEngine.Resources;
using Vec2 = System.Numerics.Vector2;
using Vec3 = System.Numerics.Vector3;

namespace WindEngine;

internal static class StaticModelFormat
{
    internal const string Type = "wind.model";
    internal const int Version = 1;
    internal const uint Magic = 0x4c444d57; // WMDL in little endian
    internal const int VertexBytes = 36; // position, normal, uv (8 floats) and RGBA8
    internal static readonly UTF8Encoding Utf8 = new(false, true);

    internal static bool IsFinite(Vec2 value) => float.IsFinite(value.X) && float.IsFinite(value.Y);
    internal static bool IsFinite(Vec3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
    internal static bool IsFinite(Vector4 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z) && float.IsFinite(value.W);
    internal static bool IsColor(Vector4 value) => IsFinite(value) && Vector4.Clamp(value, Vector4.Zero, Vector4.One) == value;

    internal static ResourceId ResolveTexture(string package, string name) =>
        name.Contains(':') ? ResourceId.Parse(name) : new ResourceId(package, name);
}
