using WindEngine.Resources.Loaders;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Numerics;
using WindEngine;
using WindEngine.Resources;
using WindEngine.Build;
using Vec3 = System.Numerics.Vector3;

internal static class StaticModelTests
{
    internal static void BundledInstances()
    {
        var directory = Directory.CreateTempSubdirectory("wind-model-test-");
        try
        {
            string file = Path.Combine(directory.FullName, "triangle.gltf");
            using (var writer = new BinaryWriter(File.Create(Path.Combine(directory.FullName, "triangle buffer.bin"))))
            {
                foreach (float component in new float[] { 0,0,0, 1,0,0, 0,1,0, 0,0, 1,0, 0,1 })
                    writer.Write(component);
            }
            File.WriteAllText(file, """
                {"asset":{"version":"2.0"},"scenes":[{"nodes":[0]}],
                 "nodes":[{"mesh":0,"translation":[2,0,0],"children":[1]},{"mesh":0,"translation":[0,3,0]}],
                 "meshes":[{"primitives":[{"attributes":{"POSITION":0,"TEXCOORD_0":1},"material":0}]}],
                 "materials":[{"alphaMode":"MASK","pbrMetallicRoughness":{"baseColorTexture":{"index":0}}}],
                 "textures":[{"source":0}],"images":[{"uri":"reference.png"}],
                 "buffers":[{"byteLength":60,"uri":"triangle%20buffer.bin"}],
                 "bufferViews":[{"buffer":0,"byteLength":60}],
                 "accessors":[{"bufferView":0,"componentType":5126,"type":"VEC3","count":3},
                              {"bufferView":0,"byteOffset":36,"componentType":5126,"type":"VEC2","count":3}]}
                """);
            var registry = new CompilerRegistry();
            new StaticModelBuildPlugin().Register(registry);
            var model = registry.Get("wind.model", 1).Compile(new("Scene", "models", file,
                new Dictionary<string, string> { ["image.0"] = "Surface" }));
            if (!model.Dependencies.SequenceEqual(new[] { "Surface" })) throw new Exception("Missing bundle image dependency.");
            var packed = new TestCatalog("garden", [model, TestCatalog.Image("Surface", "textures", 1, 1, [1,2,3,255])]);

            using var render = new RenderContext(new HeadlessGraphicsDriver(new TestHost()));
            using var resources = new ResourceManager();
            var gpu = new RecordingDevice();
            resources.Register(new ImageResourceLoader(render));
            resources.Register(new StaticModelResourceLoader(gpu, render.WhiteImage, enablePicking: true));
            resources.Mount(packed.Open());
            var scene = resources.Get<StaticModel>(new("garden", "Scene"));
            using (var loaded = scene.Load())
            {
                if (scene.Entry.Payload != null)
                    throw new Exception("Uploaded model retained its decoded bundle payload.");
                if (loaded.Value.PrimitiveCount != 2 || gpu.Uploads != 1 ||
                    loaded.Value.BoundsMin != new Vec3(2,0,0) || loaded.Value.BoundsMax != new Vec3(3,4,0))
                    throw new Exception("Instances must share uploaded geometry and preserve hierarchy bounds.");
                var ray = new Ray3D(new(2.25f, 3.25f, 2), -Vec3.UnitZ, 2);
                if (!loaded.Value.TryPick(ray, out var hit) || hit.Primitive != 1 || hit.Triangle != 0 || hit.Distance != 2 ||
                    hit.Barycentric != new Vec3(.5f, .25f, .25f) || loaded.Value.TryPick(ray with { MaxDistance = 1.99f }, out _))
                    throw new Exception("Triangle picking lost the child transform, distance or barycentric weights.");
                var outside = ray with { Origin = new(2.9f, 3.9f, 2) };
                if (!loaded.Value.TryPickBounds(outside, out _, out _) || loaded.Value.TryPick(outside, out _))
                    throw new Exception("A bounds hit outside the triangle passed narrow-phase picking.");
                loaded.Value.Draw(Matrix4x4.Identity);
                if (gpu.Draws != 2 || gpu.LastTransform.Translation != new Vec3(2,3,0))
                    throw new Exception("Incorrect child transform.");
                var world = Matrix4x4.CreateRotationY(0.75f) * Matrix4x4.CreateTranslation(5, 1, -9);
                var camera = PerspectiveCamera3D.LookAt(new(1, 2, 3), Vec3.Zero, Vec3.UnitY, 1, 1.5f, .1f, 100);
                loaded.Value.Draw(world, camera.ViewProjection);
                if (gpu.LastTransform != Matrix4x4.CreateTranslation(2, 3, 0) * (world * camera.ViewProjection))
                    throw new Exception("Instance transform must follow the imported hierarchy and precede the camera.");
                var centered = Matrix4x4.CreateTranslation(-2, 0, .5f);
                if (loaded.Value.DrawVisible(centered) != 1 || gpu.LastTransform.Translation != new Vec3(0, 0, .5f) ||
                    loaded.Value.DrawVisible(Matrix4x4.CreateTranslation(-2, -3, 1)) != 1 ||
                    loaded.Value.DrawVisible(Matrix4x4.CreateTranslation(-4, 0, 0)) != 1 ||
                    loaded.Value.DrawVisible(Matrix4x4.Identity) != 0 ||
                    loaded.Value.DrawVisible(Matrix4x4.CreateTranslation(-2, 0, -.1f)) != 0 ||
                    loaded.Value.DrawVisible(Matrix4x4.CreateTranslation(-2, 0, 1.1f)) != 0)
                    throw new Exception("Primitive culling lost a visible or touching box, or used the wrong clip depth range.");
                var other = Matrix4x4.CreateScale(2) * Matrix4x4.CreateTranslation(-2, 2, -12);
                for (int i = 0; i < 128; i++) { loaded.Value.Draw(other, camera.ViewProjection); loaded.Value.DrawVisible(centered); }
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 4096; i++)
                {
                    loaded.Value.Draw((i & 1) == 0 ? world : other, camera.ViewProjection);
                    loaded.Value.DrawVisible(centered);
                }
                long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                if (bytes != 0 || gpu.Uploads != 1) throw new Exception($"Repeated model instances allocated {bytes} B; mesh uploads: {gpu.Uploads}.");
                Console.WriteLine($"Instanced static model submission: {bytes} B, 128 warmup, 4096 samples, thread {Environment.CurrentManagedThreadId}, recording mesh device.");
            }
            if (!gpu.LastMesh.Disposed || !gpu.Texture.IsDisposed) throw new Exception("Model unload must release geometry and texture.");
            using var again = scene.Load();
            if (gpu.Uploads != 2) throw new Exception("Reload must upload a fresh mesh.");
        }
        finally { directory.Delete(true); }
    }

    private sealed class RecordingDevice : IStaticMeshDevice
    {
        public int Uploads, Draws;
        public Matrix4x4 LastTransform;
        public Mesh LastMesh;
        public Image Texture;
        public IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
        {
            if (vertices.Length != 3 || !indices.SequenceEqual(new uint[] { 0,1,2 })) throw new Exception("Triangle geometry mismatch.");
            Uploads++;
            return LastMesh = new Mesh();
        }
        public void ClearDepth(float depth = 1f) { }
        public void DrawMesh(IStaticMesh mesh, in Matrix4x4 worldViewProjection, Image texture, Vector4 tint, float alphaCutoff)
        {
            if (mesh != LastMesh || texture.IsDisposed || alphaCutoff != 0.5f || tint != Vector4.One)
                throw new Exception("Draw lost its material or geometry.");
            Draws++;
            LastTransform = worldViewProjection;
            Texture = texture;
        }
        public sealed class Mesh : IStaticMesh
        {
            public bool Disposed;
            public void Dispose() => Disposed = true;
        }
    }
}
