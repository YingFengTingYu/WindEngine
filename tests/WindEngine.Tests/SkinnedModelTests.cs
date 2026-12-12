using WindEngine.Resources.Loaders;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using WindEngine;
using WindEngine.Resources;
using WindEngine.Build;
using Vec3 = System.Numerics.Vector3;

internal static class SkinnedModelTests
{
    internal static void SampleAndDraw()
    {
        using var render = new RenderContext(new HeadlessGraphicsDriver(new TestHost()));
        using var resources = new ResourceManager();
        var device = new RecordingDevice();
        resources.Register(new ImageResourceLoader(render));
        resources.Register(new SkinnedModelResourceLoader(device, render.WhiteImage));
        byte[] data = Fixture();
        var catalog = new TestCatalog("cast", [
            new CompiledResource("Actor", "models", "wind.skinnedModel", 1, data, Dependencies: ["Cloth"]),
            new CompiledResource("Broken", "models", "wind.skinnedModel", 1, data.AsMemory(0, data.Length - 1), Dependencies: ["Cloth"]),
            TestCatalog.Image("Cloth", "textures", 1, 1, [255,255,255,255])]);
        resources.Mount(catalog.Open());
        bool rejected = false;
        try { using var broken = resources.Get<SkinnedModel>(new("cast", "Broken")).Load(); }
        catch (InvalidDataException) { rejected = true; }
        if (!rejected || device.Created != 0) throw new Exception("Truncated skeleton reached GPU setup.");
        using var lease = resources.Get<SkinnedModel>(new("cast", "Actor")).Load();
        var model = lease.Value;
        if (model.GetClipIndex("Move") != 0 || model.GetClipIndex("missing") != -1 || model.GetClipDuration(0) != 1 ||
            model.NodeCount != 2 || model.GetNodeName(1) != "joint" || model.PrimitiveCount != 1)
            throw new Exception("Skinned model metadata mismatch.");
        using var actor = model.CreateInstance();
        using var other = model.CreateInstance();
        var identity = Matrix4x4.Identity;
        var instanceWorld = Matrix4x4.CreateTranslation(9, 0, -2);
        actor.Draw(instanceWorld, identity);
        Check(new(6, 0, 0));
        actor.Sample(0, .5f);
        actor.Draw(instanceWorld, identity);
        Check(new(6.25f, .75f, 0));
        int updates = device.Updates;
        actor.Draw(instanceWorld, identity);
        if (device.Updates != updates || device.LastWorld != instanceWorld) throw new Exception("Unchanged pose was uploaded again.");
        other.Draw(identity, identity);
        Check(new(6, 0, 0));
        actor.Sample(0, -1.5f);
        actor.Draw(identity, identity);
        Check(new(6.25f, .75f, 0));
        actor.Sample(0, 5f, loop: false);
        actor.Draw(identity, identity);
        Check(new(5.75f, 0, 0));
        if (Vec3.Distance(device.Single.Normal, Vec3.Normalize(new(-1, -2, 0))) > .00001f ||
            Vec3.Distance(device.Single.Position, new(5, -2, 0)) > .00001f)
            throw new Exception("Nonuniformly scaled single-weight joint produced the wrong normal or position.");
        actor.SampleBlended(0, 1, 1, 0, .5f, loopFirst: false);
        actor.Draw(identity, identity);
        Check(new(6.25f, 1.125f, 0));
        actor.SampleLayered(0, .5f, 2, .25f);
        actor.Draw(identity, identity);
        // Override turns off the child's rotation; root translation continues following Move.
        Check(new(7, 0, 0));

        for (int i = 0; i < 128; i++) AnimatedDraw(i);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 4096; i++) AnimatedDraw(i);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        if (allocated != 0 || device.Created != 2) throw new Exception($"Animation allocated {allocated} B, created {device.Created} meshes.");
        Console.WriteLine($"Skinned pose sample, blend, skin, update and draw: {allocated} B, thread {Environment.CurrentManagedThreadId}, 128 warmup, 4096 samples, recording mesh device.");
        actor.Dispose();
        other.Dispose();
        if (device.Destroyed != 2) throw new Exception("Dynamic geometry was not released exactly once.");

        void Check(Vec3 expected)
        {
            if (Vec3.Distance(device.Position, expected) > .00001f)
                throw new Exception($"Skinned vertex {device.Position}, expected {expected}.");
        }
        void AnimatedDraw(int i)
        {
            actor.SampleBlended(0, i * .013f, 1, i * .02f, .35f);
            actor.Draw(instanceWorld, identity);
        }
    }

    private static byte[] Fixture(params int[] palettes) => FixtureForMode(false, palettes);

    private static byte[] FixtureForMode(bool transparent, params int[] palettes)
    {
        if (palettes.Length == 0) palettes = [2];
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("WSK1"u8);
        w.Write(1); w.Write(2); w.Write(1); w.Write(palettes.Length); w.Write(3);
        Node("root", -1, 2); Node("joint", 0, 3);
        Text("Cloth"); Values(1, 1, 1, 1, transparent ? -1 : .5f);
        foreach (int jointCount in palettes)
        {
            w.Write(0); w.Write(jointCount);
            Bind(0, -2);
            for (int j = 1; j < jointCount; j++) Bind(1, -5);
            w.Write(3); w.Write(3);
            for (int i = 0; i < 3; i++)
            {
                float depth = transparent ? .25f * jointCount : 0;
                if (i == 2) Values(6, i, depth, 1, 1, 0, .25f, .75f);
                else Values(6, i, depth, 0, 0, 1, .25f, .75f);
                w.Write(uint.MaxValue);
                foreach (ushort joint in new ushort[] { 0, 1, 0, 1 }) w.Write(joint);
                if (i == 2) Values(0, 1, 0, 0);
                else Values(.125f, .25f, .125f, .5f);
            }
            w.Write(0u); w.Write(1u); w.Write(2u);
        }
        Text("Move"); w.Write(1f); w.Write(3);
        Track(0, 0, 0); Values(0, 2, 0, 0, 1, 4, 0, 0);
        Track(1, 1, 0); Values(0, 0, 0, 0, 1, 1, 0, 0, 1, 0);
        Track(1, 2, 1); Values(0, 1, 1, 1, 1, 2, 1, 1);
        Text("Rest"); w.Write(1f); w.Write(0);
        Text("Upper"); w.Write(1f); w.Write(1);
        Track(1, 1, 1); Values(0, 0, 0, 0, 1, 1, 0, 0, 0, 1);
        return stream.ToArray();

        void Text(string s) { byte[] bytes = Encoding.UTF8.GetBytes(s); w.Write(bytes.Length); w.Write(bytes); }
        void Values(params float[] floats) { foreach (float value in floats) w.Write(value); }
        void Node(string name, int parent, float x) { Text(name); w.Write(parent); Values(x,0,0, 0,0,0,1, 1,1,1); }
        void Bind(int index, float x) { w.Write(index); Values(1,0,0,0, 0,1,0,0, 0,0,1,0, x,0,0,1); }
        void Track(int node, byte property, byte mode) { w.Write(node); w.Write(property); w.Write(mode); w.Write(2); }
    }

    internal static void LitTransparentPose()
    {
        using var render = new RenderContext(new HeadlessGraphicsDriver(new TestHost()));
        using var resources = new ResourceManager();
        var device = new RecordingDevice { Recorded = [] };
        resources.Register(new ImageResourceLoader(render));
        resources.Register(new SkinnedModelResourceLoader(device, render.WhiteImage, enableLighting: true));
        var pack = new TestCatalog("cast", [
            new CompiledResource("Actor", "models", "wind.skinnedModel", 1, FixtureForMode(true, 2, 3), Dependencies: ["Cloth"]),
            TestCatalog.Image("Cloth", "textures", 1, 1, [255,255,255,255])]);
        resources.Mount(pack.Open());
        using var lease = resources.Get<SkinnedModel>(new("cast", "Actor")).Load();
        using var actor = lease.Value.CreateInstance();
        var lighting = MeshLighting3D.Unlit with { Fog = new(Vec3.UnitY, new Vec3(0, 0, -10), 0, 1) };
        actor.Sample(0, .5f);
        actor.Draw(Matrix4x4.Identity, Matrix4x4.Identity, lighting);
        if (device.Recorded.Count != 2 || device.Recorded[0].Position.Z != .75f || device.Recorded[1].Position.Z != .5f ||
            device.Recorded[0].Position.X != 6.25f || device.Recorded[0].Normal != Vec3.UnitY || device.Recorded[0].Color.X != 0)
            throw new Exception("Skinned fog or transparent pose sorting failed.");
        int uploads = device.Updates;
        actor.Draw(Matrix4x4.Identity, Matrix4x4.Identity, lighting);
        if (device.Updates != uploads) throw new Exception("Identical lit pose uploaded again.");
        device.Recorded.Clear();
        actor.Draw(0, 2, Matrix4x4.Identity, Matrix4x4.Identity);
        if (device.Recorded[0].Position.Z != .5f || device.Recorded[1].Position.Z != .75f) throw new Exception("Explicit primitive range lost source order.");
    }

    internal static void SharedGpuGeometry()
    {
        if (Marshal.SizeOf<MeshSkinWeights>() != 24 || Marshal.OffsetOf<MeshSkinWeights>(nameof(MeshSkinWeights.Weights)).ToInt32() != 8)
            throw new Exception("Incorrect GPU weight layout.");
        RejectWeights(new(0, 0, 0, 2, new Vector4(1, 0, 0, 0))); // Shaders may fetch a zero-weight joint.
        RejectWeights(new(0, 0, 0, 0, new Vector4(float.NaN, 1, 0, 0)));
        RejectWeights(new(0, 0, 0, 0, new Vector4(.5f, .25f, 0, 0)));
        RejectWeights(new(0, 0, 0, 0, new Vector4(1, 1, -1, 0)));
        MeshSkinWeights.ValidatePalette([], 0); // Shared backend entry point for a static mesh.
        using var render = new RenderContext(new HeadlessGraphicsDriver(new TestHost()));
        var pack = new TestCatalog("skin", [
            new CompiledResource("Mixed", "meshes", "wind.skinnedModel", 1, Fixture(2, 3), Dependencies: ["Cloth"]),
            new CompiledResource("Actor", "meshes", "wind.skinnedModel", 1, Fixture(2), Dependencies: ["Cloth"]),
            TestCatalog.Image("Cloth", "textures", 1, 1, [255,255,255,255])]);
        var gpu = new GpuDevice();
        using (var resources = Open(gpu))
        using (var lease = resources.Get<SkinnedModel>(new("skin", "Actor")).Load())
        {
            using var actor = lease.Value.CreateInstance();
            using var other = lease.Value.CreateInstance();
            if (!actor.UsesGpuSkinning || actor.GpuPrimitiveCount != 1 || gpu.Uploads != 1) throw new Exception("GPU geometry was not shared.");
            actor.Sample(0, .5f);
            Draw(actor);
            Vec3 first = gpu.Position;
            actor.Draw(0, 1, Matrix4x4.Identity, Matrix4x4.Identity, null, render.WhiteImage);
            if (gpu.Texture != render.WhiteImage) throw new Exception("Diffuse texture replacement did not reach the draw.");
            Draw(other);
            if (gpu.Texture == render.WhiteImage) throw new Exception("A replacement texture leaked into another instance.");
            if (Vec3.Distance(first, new(6.25f, .75f, 0)) > .00001f || gpu.Position != new Vec3(6, 0, 0))
                throw new Exception("Concurrent instance poses shared a mutable palette.");
            Draw(actor);
            if (gpu.Position != first) throw new Exception("Another instance overwrote the stored pose.");
            for (int i = 0; i < 128; i++) AnimatedDraw(actor, other, i);
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 4096; i++) AnimatedDraw(actor, other, i);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            if (bytes != 0) throw new Exception($"GPU pose submission allocated {bytes} bytes.");
            Console.WriteLine($"GPU palette submission: {bytes} B, two animated instances, 128 warmup pairs, 4096 measured pairs, thread {Environment.CurrentManagedThreadId}, recording mesh device.");
            actor.Dispose();
            other.Dispose();
            if (gpu.Releases != 0) throw new Exception("Releasing an instance destroyed shared geometry.");
        }
        if (gpu.Releases != 1) throw new Exception("Model did not release its shared GPU mesh exactly once.");
        var mixed = new CombinedDevice();
        using (var resources = Open(mixed))
        using (var lease = resources.Get<SkinnedModel>(new("skin", "Mixed")).Load())
        {
            using var a = lease.Value.CreateInstance();
            using var b = lease.Value.CreateInstance();
            if (a.GetNodeTransform(1).Translation != new Vec3(5, 0, 0))
                throw new Exception("Attachment transform omitted its parent.");
            a.Sample(0, .5f);
            if (a.GetNodeTransform(1) == b.GetNodeTransform(1)) throw new Exception("Attachment transform ignored sampled pose.");
            mixed.Position = mixed.Cpu.Position = new Vec3(-100);
            a.Draw(1, 1, Matrix4x4.Identity, Matrix4x4.Identity);
            if (mixed.Position != new Vec3(-100) || mixed.Cpu.Position == new Vec3(-100))
                throw new Exception("Equipment-only draw rendered the body or skipped the equipment.");
            Draw(a);
            if (a.UsesGpuSkinning || a.GpuPrimitiveCount != 1 || mixed.Uploads != 1 || mixed.Cpu.Created != 2 ||
                mixed.Cpu.Updates != 1 || Vec3.Distance(mixed.Cpu.Position, mixed.Position) > .00001f)
                throw new Exception("Per-primitive joint limit did not preserve the CPU fallback pose.");
        }
        if (mixed.Releases != 1 || mixed.Cpu.Destroyed != 2) throw new Exception("Mixed geometry ownership mismatch.");
        var unsupported = new CombinedDevice { Limit = 4, RejectCount = 3 };
        using (var resources = Open(unsupported))
        using (var lease = resources.Get<SkinnedModel>(new("skin", "Mixed")).Load())
        using (var actor = lease.Value.CreateInstance())
            if (actor.GpuPrimitiveCount != 1 || unsupported.Cpu.Created != 1) throw new Exception("Unsupported GPU mesh did not fall back.");

        var failing = new GpuDevice { Limit = 4, FailUpload = 2 };
        using (var resources = Open(failing))
        {
            var asset = resources.Get<SkinnedModel>(new("skin", "Mixed"));
            try { using var failed = asset.Load(); throw new Exception("Unexpected success uploading a failed GPU mesh."); }
            catch (IOException) { }
            if (failing.Releases != 1) throw new Exception("A partially uploaded model leaked its first primitive.");
            using var retry = asset.Load();
            if (retry.Value.GpuPrimitiveCount != 2) throw new Exception("Failed GPU upload could not be retried.");
        }
        if (failing.Releases != 3) throw new Exception("GPU primitive released twice after retry.");

        ResourceManager Open(IStaticMeshDevice device)
        {
            var resources = new ResourceManager();
            resources.Register(new ImageResourceLoader(render));
            resources.Register(new SkinnedModelResourceLoader(device, render.WhiteImage));
            resources.Mount(pack.Open());
            return resources;
        }
        static void Draw(SkinnedModelInstance actor) => actor.Draw(Matrix4x4.Identity, Matrix4x4.Identity);
        static void RejectWeights(MeshSkinWeights skin)
        {
            try { MeshSkinWeights.Validate([default], [0, 0, 0], [skin], 2, 8); }
            catch (ArgumentException) { return; }
            throw new Exception("Invalid GPU skin weights accepted.");
        }
        static void AnimatedDraw(SkinnedModelInstance a, SkinnedModelInstance b, int i)
        {
            a.Sample(0, i / 60f);
            b.Sample(0, i / 60f + .3f);
            Draw(a);
            Draw(b);
        }
    }

    private class GpuDevice : ISkinnedMeshDevice
    {
        public int Limit = 2, RejectCount, FailUpload;
        public int Uploads, Releases;
        public Image Texture;
        public int MaxSkinJoints => Limit;
        public Vec3 Position;
        private sealed class Handle(GpuDevice owner, Vec3 source, MeshSkinWeights skin, int count) : IStaticMesh
        {
            public readonly Vec3 Source = source;
            public readonly MeshSkinWeights Skin = skin;
            public readonly int Count = count;
            public void Dispose() => owner.Releases++;
        }
        public IStaticMesh CreateSkinnedMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices, ReadOnlySpan<MeshSkinWeights> weights, int jointCount)
        {
            MeshSkinWeights.Validate(vertices, indices, weights, jointCount, Limit);
            if (jointCount == RejectCount) throw new NotSupportedException();
            if (++Uploads == FailUpload) throw new IOException("Simulated upload failure.");
            return new Handle(this, vertices[0].Position, weights[0], jointCount);
        }
        public void DrawSkinnedMesh(IStaticMesh mesh, ReadOnlySpan<Matrix4x4> palette, in Matrix4x4 worldViewProjection, Image texture, Vector4 tint, float alphaCutoff)
        {
            var handle = (Handle)mesh;
            MeshSkinWeights.ValidatePalette(palette, handle.Count);
            var s = handle.Skin;
            Vec3 p = handle.Source;
            Position = Vec3.Transform(p, palette[s.A]) * s.Weights.X + Vec3.Transform(p, palette[s.B]) * s.Weights.Y +
                Vec3.Transform(p, palette[s.C]) * s.Weights.Z + Vec3.Transform(p, palette[s.D]) * s.Weights.W;
            Texture = texture;
            if (texture.IsDisposed || alphaCutoff != .5f || tint != Vector4.One) throw new Exception("GPU skin material changed.");
        }
        public void ClearDepth(float depth = 1f) { }
        public IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices) => throw new NotSupportedException();
        public virtual void DrawMesh(IStaticMesh mesh, in Matrix4x4 worldViewProjection, Image texture, Vector4 tint, float alphaCutoff) => throw new NotSupportedException();
    }

    private sealed class CombinedDevice : GpuDevice, IDynamicMeshDevice
    {
        public readonly RecordingDevice Cpu = new();
        public IStaticMesh CreateDynamicMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices) => Cpu.CreateDynamicMesh(vertices, indices);
        public void UpdateMeshVertices(IStaticMesh mesh, ReadOnlySpan<MeshVertex3D> vertices) => Cpu.UpdateMeshVertices(mesh, vertices);
        public override void DrawMesh(IStaticMesh mesh, in Matrix4x4 worldViewProjection, Image texture, Vector4 tint, float alphaCutoff) =>
            Cpu.DrawMesh(mesh, worldViewProjection, texture, tint, alphaCutoff);
    }

    private sealed class RecordingDevice : IDynamicMeshDevice
    {
        public int Created, Updates, Destroyed;
        public List<MeshVertex3D> Recorded;
        public Vec3 Position;
        public MeshVertex3D Single;
        public Matrix4x4 LastWorld;
        private sealed class Mesh(RecordingDevice device, MeshVertex3D first) : IStaticMesh
        {
            public MeshVertex3D Vertex = first;
            public void Dispose() => device.Destroyed++;
        }
        public IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices) => throw new NotSupportedException();
        public IStaticMesh CreateDynamicMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
        {
            MeshVertex3D.Validate(vertices, indices);
            Created++;
            return new Mesh(this, vertices[0]);
        }
        public void UpdateMeshVertices(IStaticMesh mesh, ReadOnlySpan<MeshVertex3D> vertices)
        {
            Updates++;
            ((Mesh)mesh).Vertex = vertices[0];
            Single = vertices[2];
        }
        public void ClearDepth(float depth = 1f) { }
        public void DrawMesh(IStaticMesh mesh, in Matrix4x4 worldViewProjection, Image texture, Vector4 tint, float alphaCutoff)
        {
            var vertex = ((Mesh)mesh).Vertex;
            if (Recorded != null)
            {
                if (alphaCutoff != MeshMaterial3D.Blended || tint.W != -2) throw new Exception("Lit alpha blend state mismatch.");
                Recorded.Add(vertex);
                return;
            }
            if (texture.IsDisposed || alphaCutoff != .5f || tint != Vector4.One || vertex.TexCoord.X != .25f ||
                vertex.Color != Vector4.One || vertex.Normal != Vec3.UnitZ) throw new Exception("Skinned material attributes changed.");
            Position = vertex.Position;
            LastWorld = worldViewProjection;
        }
    }
}
