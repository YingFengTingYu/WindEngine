using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Numerics;
using WindEngine;
using WindEngine.Resources;
using WindEngine.Build;
using Vec3 = System.Numerics.Vector3;

internal static class SkinnedGltfTests
{
    internal static void CompileAndSample()
    {
        var dir = Directory.CreateTempSubdirectory("wind-skinned-gltf-");
        try
        {
            string source = Path.Combine(dir.FullName, "actor.gltf");
            string buffer = Path.Combine(dir.FullName, "mesh.bin");
            using (var writer = new BinaryWriter(File.Create(buffer)))
            {
                foreach (float value in new float[] { 0,0,0, 1,0,0, 0,1,0 }) writer.Write(value);
                writer.Write(new byte[12]); // one palette entry
                writer.Write(new byte[] {255,0,0,0, 255,0,0,0, 255,0,0,0});
                foreach (float value in new float[] {0,1, 11,0,0, 13,0,0}) writer.Write(value);
                foreach (float value in new float[] {1,0,0,0, 0,1,0,0, 0,0,1,0, -10,0,0,1}) writer.Write(value);
            }
            File.WriteAllText(source, """
                {"asset":{"version":"2.0"},"scenes":[{"nodes":[1,0]}],
                 "nodes":[{"mesh":0,"skin":0},{"children":[2],"translation":[5,0,0]},{"name":"joint"}],
                 "meshes":[{"primitives":[{"attributes":{"POSITION":0,"JOINTS_0":1,"WEIGHTS_0":2}}]}],
                 "skins":[{"joints":[2],"inverseBindMatrices":5}],
                 "animations":[{"name":"Step","samplers":[{"input":3,"output":4,"interpolation":"STEP"}],
                                "channels":[{"target":{"node":2,"path":"translation"},"sampler":0}]}],
                 "buffers":[{"uri":"mesh.bin","byteLength":156}],"bufferViews":[{"buffer":0,"byteLength":156}],
                 "accessors":[{"bufferView":0,"componentType":5126,"type":"VEC3","count":3},
                  {"bufferView":0,"byteOffset":36,"componentType":5121,"type":"VEC4","count":3},
                  {"bufferView":0,"byteOffset":48,"componentType":5121,"normalized":true,"type":"VEC4","count":3},
                  {"bufferView":0,"byteOffset":60,"componentType":5126,"type":"SCALAR","count":2},
                  {"bufferView":0,"byteOffset":68,"componentType":5126,"type":"VEC3","count":2},
                  {"bufferView":0,"byteOffset":92,"componentType":5126,"type":"MAT4","count":1}]}
                """);
            var registry = new CompilerRegistry();
            new StaticModelBuildPlugin().Register(registry);
            var compiler = registry.Get("wind.skinnedModel", 1);
            var input = new ResourceBuildInput("Actor", "models", source, null);
            var packed = new TestCatalog("scene", [compiler.Compile(input)]);
            using var render = new RenderContext(new HeadlessGraphicsDriver(new TestHost()));
            using var resources = new ResourceManager();
            var device = new Device();
            resources.Register(new SkinnedModelResourceLoader(device, render.WhiteImage));
            resources.Mount(packed.Open());
            using var asset = resources.Get<SkinnedModel>(new("scene","Actor")).Load();
            using var instance = asset.Value.CreateInstance();
            int clip = asset.Value.GetClipIndex("Step");
            foreach (var (time, x) in new[] {(.5f,6f), (1f,8f)})
            {
                instance.Sample(clip, time, false);
                instance.Draw(Matrix4x4.Identity, Matrix4x4.Identity);
                if (device.First != new Vec3(x,0,0)) throw new Exception("glTF hierarchy, inverse bind or STEP key mismatch.");
            }
            using (var stream = File.OpenWrite(buffer)) { stream.Position = 36; stream.WriteByte(1); }
            try { compiler.Compile(input); }
            catch (InvalidDataException) { return; }
            throw new Exception("Importer accepted an out-of-palette joint.");
        }
        finally { dir.Delete(true); }
    }

    private sealed class Device : IDynamicMeshDevice
    {
        private sealed class Mesh : IStaticMesh { public void Dispose() { } }
        public Vec3 First;
        public IStaticMesh CreateDynamicMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices) => new Mesh();
        public void UpdateMeshVertices(IStaticMesh mesh, ReadOnlySpan<MeshVertex3D> vertices) => First = vertices[0].Position;
        public IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices) => throw new NotSupportedException();
        public void ClearDepth(float depth = 1) { }
        public void DrawMesh(IStaticMesh mesh, in Matrix4x4 matrix, Image image, Vector4 tint, float cutoff = 0) { }
    }
}
