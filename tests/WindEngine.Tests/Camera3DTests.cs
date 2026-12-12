using WindEngine.Graphics.Geometry;
using System.Numerics;
using WindEngine;
using Vec2 = System.Numerics.Vector2;
using Vec3 = System.Numerics.Vector3;

internal static class Camera3DTests
{
    internal static void ProjectionAndRays()
    {
        var camera = PerspectiveCamera3D.LookAt(Vec3.Zero, -Vec3.UnitZ, Vec3.UnitY, MathF.PI / 2, 2, 1, 20);
        Rect view = new(7, 11, 320, 160);
        ExpectProject(camera, view, new(0, 0, -1), new(167, 91, 0));
        ExpectProject(camera, view, new(0, 0, -20), new(167, 91, 1));
        ExpectProject(camera, view, new(-4, 2, -2), new(7, 11, 10f / 19));
        ExpectProject(camera, view, new(5, -2, -2), new(367, 171, 10f / 19));
        if (!camera.TryGetScreenRay(new(167, 91), view, out var central) || central.Origin != -Vec3.UnitZ ||
            central.Direction != -Vec3.UnitZ || central.MaxDistance != 19) throw new Exception("Incorrect central near/far ray.");
        if (camera.TryProject(new(0, 0, -.99f), view, out _) || camera.TryProject(new(0, 0, -20.1f), view, out _) ||
            camera.TryProject(Vec3.UnitZ, view, out _) || camera.TryProject(new(float.NaN, 1, 1), view, out _) ||
            camera.TryUnproject(new(0, 0, 1.1f), view, out _) || camera.TryUnproject(new(0, 0, float.NaN), view, out _) ||
            camera.TryGetScreenRay(new(float.PositiveInfinity, 4), view, out _) ||
            camera.TryGetScreenRay(default, new(0, 0, 1, 0), out _) || default(PerspectiveCamera3D).TryProject(Vec3.Zero, view, out _))
            throw new Exception("Invalid camera or point accepted.");

        var position = new Vec3(-8, 4, 9);
        var target = new Vec3(3, 2, -7);
        var up = new Vec3(.5f, 1, .25f);
        Rect portrait = new(-13, 37, 150, 300);
        var rotated = PerspectiveCamera3D.LookAt(position, target, up, .93f, .5f, .4f, 90);
        Vec3 world = target + new Vec3(.1f, -.8f, 1.2f);
        Vector4 clip = Vector4.Transform(new Vector4(world, 1), rotated.ViewProjection);
        Vec3 expected = new(portrait.X + (1 + clip.X / clip.W) * portrait.Width / 2,
            portrait.Y + (1 - clip.Y / clip.W) * portrait.Height / 2, clip.Z / clip.W);
        ExpectProject(rotated, portrait, world, expected);
        if (!rotated.TryUnproject(expected, portrait, out Vec3 recovered) || Vec3.Distance(world, recovered) > .001f)
            throw new Exception("Rolled camera projection did not invert.");
        Vec2 point = new(portrait.X + .5f, portrait.Y + .5f);
        if (!rotated.TryGetScreenRay(point, portrait, out var ray) || MathF.Abs(ray.Direction.Length() - 1) > .00001f ||
            !rotated.TryUnproject(new(point, 0), portrait, out var near) || Vec3.Distance(ray.Origin, near) > .0001f ||
            !rotated.TryUnproject(new(point, 1), portrait, out var far) || Vec3.Distance(ray.Origin + ray.MaxDistance * ray.Direction, far) > .001f)
            throw new Exception("Off-axis picking ray differs from its clip endpoints.");
        if (!rotated.TryProject(near, portrait, out var nearScreen) || !rotated.TryProject(far, portrait, out var farScreen) ||
            MathF.Abs(nearScreen.Z) > .00001f || MathF.Abs(farScreen.Z - 1) > .00001f)
            throw new Exception("A rotated camera rejected its own unprojected near or far endpoint.");
        var wideDepth = PerspectiveCamera3D.LookAt(Vec3.Zero, -Vec3.UnitZ, Vec3.UnitY, 1f, 2f, .001f, 1e8f);
        if (!wideDepth.TryUnproject(new(167, 91, 1), view, out var horizon) || horizon.Z != -1e8f)
            throw new Exception("The finite far endpoint was lost to depth precision.");

        for (int i = 0; i < 128; i++) RoundTrip(rotated, portrait, world);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 4096; i++) RoundTrip(rotated, portrait, world);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        if (allocated != 0) throw new Exception($"Camera queries allocated {allocated} bytes.");
        Console.WriteLine($"Camera project/unproject/pick: {allocated} B, 128 warmup, 4096 samples, thread {Environment.CurrentManagedThreadId}.");
    }

    private static void ExpectProject(PerspectiveCamera3D camera, Rect viewport, Vec3 world, Vec3 expected)
    {
        if (!camera.TryProject(world, viewport, out Vec3 actual) || Vec3.Distance(actual, expected) > .0001f)
            throw new Exception($"Screen projection {actual}, expected {expected}.");
    }

    private static void RoundTrip(in PerspectiveCamera3D camera, Rect viewport, Vec3 world)
    {
        if (!camera.TryProject(world, viewport, out Vec3 p) || !camera.TryUnproject(p, viewport, out _) ||
            !camera.TryGetScreenRay(new(p.X, p.Y), viewport, out _)) throw new Exception("Valid point rejected.");
    }
}
