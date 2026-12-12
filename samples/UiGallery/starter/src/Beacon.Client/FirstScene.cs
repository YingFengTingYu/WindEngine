using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using System.Numerics;
using WindEngine;
using Vector2 = System.Numerics.Vector2;
using Vector3 = System.Numerics.Vector3;

namespace Beacon.Client;

public sealed class FirstScene(AppHostServices services) : Application(services)
{
    private IStaticMeshDevice device = null!;
    private IStaticMesh cube = null!;
    private float angle;

    protected override void OnInitialize()
    {
        device = StaticMeshDevices.Get(Render.GraphicsDriver);
        cube = CreateCube(device);
    }

    protected override void OnUpdate(TimeSpan elapsed) => angle += (float)elapsed.TotalSeconds;

    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        graphics.Clear(new Color(16, 29, 46));
        Draw(device, cube, (float)Render.ScreenWidth / Render.ScreenHeight, angle);
    }

    public static void Draw(IStaticMeshDevice device, IStaticMesh cube, float aspect, float angle)
    {
        var view = Matrix4x4.CreateLookAt(new Vector3(0, 2.7f, 6), Vector3.Zero, Vector3.UnitY);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(.82f, aspect, .1f, 50f);
        var first = Matrix4x4.CreateRotationY(angle) * Matrix4x4.CreateTranslation(.44f, .05f, .7f);
        var second = Matrix4x4.CreateScale(.88f) * Matrix4x4.CreateRotationY(-angle)
            * Matrix4x4.CreateTranslation(-.65f, -.26f, -.48f);
        device.ClearDepth();
        device.DrawMesh(cube, first * view * projection, null, new Vector4(.52f, 1f, .92f, 1f));
        device.DrawMesh(cube, second * view * projection, null, new Vector4(1f, .77f, .48f, 1f));
    }

    public static IStaticMesh CreateCube(IStaticMeshDevice device)
    {
        var vertices = new MeshVertex3D[24];
        var indices = new uint[36];
        Vector3[] normals = [Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ];
        float[] shades = [.58f, .8f, 1f, .38f, .86f, .69f];
        for (int face = 0; face < normals.Length; face++)
        {
            Vector3 normal = normals[face];
            Vector3 right = face is 2 or 3 ? Vector3.UnitX : Vector3.Cross(Vector3.UnitY, normal);
            Vector3 up = Vector3.Cross(normal, right);
            Vector4 color = new(shades[face], shades[face], shades[face], 1f);
            int v = face * 4;
            vertices[v] = new((normal - right - up) * .65f, normal, Vector2.Zero, color);
            vertices[v + 1] = new((normal + right - up) * .65f, normal, Vector2.UnitX, color);
            vertices[v + 2] = new((normal + right + up) * .65f, normal, Vector2.One, color);
            vertices[v + 3] = new((normal - right + up) * .65f, normal, Vector2.UnitY, color);
            int i = face * 6;
            indices[i] = indices[i + 3] = (uint)v;
            indices[i + 1] = (uint)(v + 1);
            indices[i + 2] = indices[i + 4] = (uint)(v + 2);
            indices[i + 5] = (uint)(v + 3);
        }
        return device.CreateMesh(vertices, indices);
    }

    protected override void OnDispose() => cube?.Dispose();
}
