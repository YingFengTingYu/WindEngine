using WindEngine.Resources.Loaders;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Geometry;
using System.Numerics;
using System.Text;
using WindEngine;
using WindEngine.Resources;
using WindEngine.Build;
using WindEngine.Particles.Cocos;
using WindEngine.Particles.Cocos.Build;
using Vec2 = System.Numerics.Vector2;

internal static class CocosParticleTests
{
    private const string Plist = """
        <?xml version="1.0"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0"><dict>
        <key>maxParticles</key><integer>700</integer>
        <key>particleLifespan</key><real>6</real>
        <key>emissionRate</key><integer>50</integer>
        <key>duration</key><integer>-1</integer>
        <key>sourcePositionx</key><integer>17.25</integer>
        <key>sourcePositiony</key><real>32</real>
        <key>gravityy</key><real>-100</real><key>gravityy</key><real>-15</real>
        <key>startParticleSize</key><real>10</real>
        <key>finishParticleSize</key><real>-1</real>
        <key>startColorRed</key><real>1</real><key>startColorAlpha</key><real>1</real>
        <key>finishColorRed</key><real>1</real><key>finishColorAlpha</key><real>0</real>
        <key>blendFuncSource</key><integer>770</integer>
        <key>blendFuncDestination</key><integer>1</integer>
        <key>textureFileName</key><string>snow.png</string>
        </dict></plist>
        """;

    public static void ResourceContract()
    {
        CocosParticleCompiler compiler = new();
        CocosParticleResourceLoader loader = new();
        Check(compiler.Type == "wind.cocos-particle" && compiler.Type == loader.Type, "Particle resource type");
        Check(compiler.FormatVersion == 1 && compiler.FormatVersion == loader.FormatVersion, "Particle resource version");
        Check(compiler.CSharpType == $"global::{typeof(ParticleAsset).FullName}", "Generated particle handle type");
        Check(typeof(ParticleAsset).Assembly.GetName().Name == "WindEngine.Particles.Cocos", "Particle runtime assembly");
        Check(typeof(CocosParticleBuildPlugin).Assembly.GetName().Name == "WindEngine.Particles.Cocos.Build", "Particle plugin assembly");
    }

    public static void Import()
    {
        using MemoryStream input = new(Encoding.UTF8.GetBytes(Plist));
        CocosParticleImport imported = CocosParticlePlist.Read(input);
        ParticleDefinition d = imported.Definition;
        Near(d.EmissionRate, 700f / 6);
        Near(d.Position.X, 17.25f);
        Near(d.Gravity.Y, -15);
        Check(imported.TextureFileName == "snow.png", "Texture name");
        byte[] bytes = ParticleDefinitionBinary.Write(d);
        using MemoryStream binary = new(bytes);
        Check(ParticleDefinitionBinary.Read(binary) == d, "Compiled definition preserves all fields");
        using MemoryStream extra = new([.. bytes, 0]);
        Throws<InvalidDataException>(() => ParticleDefinitionBinary.Read(extra));
        using MemoryStream truncated = new(bytes[..^1]);
        Throws<EndOfStreamException>(() => ParticleDefinitionBinary.Read(truncated));
        Throws<InvalidDataException>(() => (d with { Life = 0 }).Validate());
        Throws<InvalidDataException>(() => (d with { Speed = float.NaN }).Validate());
        Throws<NotSupportedException>(() => (d with { BlendSource = 123 }).Validate());
        ParticleSystem system = new(d);
        system.EmissionRate = 0;
        system.AddParticle();
        Near(system.GetParticle(0).Position.X, 17.25f); // plist position is the node position, not an extra per-particle offset.
    }

    public static void Simulation()
    {
        ParticleDefinition d = new()
        {
            MaxParticles = 8,
            Life = 2,
            Angle = 90,
            Speed = 10,
            Gravity = new(0, -2),
            StartSize = 8,
            EndSize = -1,
            StartColor = Vector4.One,
            EndColor = new(1, 1, 1, 0),
            EndSpin = 80
        };
        ParticleSystem gravity = new(d) { EmissionRate = 0 };
        Check(gravity.AddParticle(), "Manual emission");
        gravity.Update(0.5f);
        ParticleSnapshot p = gravity.GetParticle(0);
        Near(p.Position.X, 0); Near(p.Position.Y, 4.5f); Near(p.TimeToLive, 1.5f);
        Near(p.Color.W, 0.75f); Near(p.Size, 8); Near(p.Rotation, 20);
        ParticleSystem radius = new(d with { EmitterMode = ParticleEmitterMode.Radius, Angle = 0, StartRadius = 10, EndRadius = 2, RotatePerSecond = 90 }) { EmissionRate = 0 };
        radius.AddParticle(); radius.Update(1);
        Near(radius.GetParticle(0).Position.X, 0); Near(radius.GetParticle(0).Position.Y, -6);
        ParticleSystem flipped = new(d with { YCoordFlipped = -1 }) { EmissionRate = 0 };
        flipped.AddParticle(); flipped.Update(0.5f);
        Near(flipped.GetParticle(0).Position.Y, -4.5f);
        ParticleSystem emission = new(new() { MaxParticles = 2, Life = 1, Duration = 0.5f });
        emission.Update(0.5f);
        Check(emission.Count == 0 && emission.IsActive, "Cocos uses strict emission and duration boundaries");
        emission.Update(0.25f);
        Check(emission.Count == 1 && !emission.IsActive, "Emission precedes finite-duration stop");
        emission.Update(1);
        Check(emission.IsFinished, "Stopped particles drain");
        emission.Reset(7);
        Check(emission.IsActive && emission.Count == 0 && emission.Elapsed == 0, "Reset starts clean");
        Throws<ArgumentOutOfRangeException>(() => emission.Update(float.NaN));
        Throws<ArgumentOutOfRangeException>(() => emission.Update(-1));
        ParticleSystem full = new(new() { MaxParticles = 1, Life = 10 }) { EmissionRate = 100 };
        full.AddParticle(); Check(!full.AddParticle(), "Fixed capacity");
        full.Update(11); Check(full.Count == 0, "Full emitters expire");
        full.Update(0.001f); Check(full.Count == 0, "Full emitters do not accumulate an emission backlog");

        ParticleDefinition random = d with { LifeVariance = 0.7f, SpeedVariance = 20, PositionVariance = new(30, 50), StartColorVariance = Vector4.One };
        ParticleSystem first = new(random, 31), second = new(random, 31);
        for (int frame = 0; frame < 300; frame++)
        {
            first.Update(1f / 60); second.Update(1f / 60);
            Check(first.Count == second.Count, "Seeded counts");
            for (int index = 0; index < first.Count; index++) { Check(first.GetParticle(index) == second.GetParticle(index), "Seeded trajectories"); }
        }
        // Warmed-up CPU updates must not allocate a managed object for every particle/frame.
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 300; frame++) { first.Update(1f / 60); }
        Check(GC.GetAllocatedBytesForCurrentThread() == before, "CPU simulation allocates no per-frame objects");
    }

    public static void Transforms()
    {
        foreach (ParticlePositionType type in Enum.GetValues<ParticlePositionType>())
        {
            ParticleSystem system = new(new() { Life = 10 }) { EmissionRate = 0, PositionType = type, Position = new(10, 20), ParentTransform = Matrix3x2.CreateTranslation(100, 200) };
            system.AddParticle();
            system.Position = new(30, 40);
            system.ParentTransform = Matrix3x2.CreateTranslation(300, 400);
            Vec2 expected = type switch
            {
                ParticlePositionType.Free => new(110, 220),
                ParticlePositionType.Relative => new(310, 420),
                _ => new(330, 440)
            };
            Check(system.GetParticle(0).Position == expected, type.ToString());
            if (type != ParticlePositionType.Grouped) { Throws<InvalidOperationException>(() => system.PositionType = ParticlePositionType.Grouped); }
        }
        ParticleSystem free = new(new() { Life = 10, Speed = 2 }) { EmissionRate = 0, Position = new(3, 4) };
        free.AddParticle();
        free.LocalTransform = Matrix3x2.CreateScale(2) * Matrix3x2.CreateRotation(MathF.PI / 2) * Matrix3x2.CreateTranslation(100, 200);
        free.Update(1);
        Near(free.GetParticle(0).Position.X, 3); Near(free.GetParticle(0).Position.Y, 8);
        ParticleSystem radial = new(new() { Life = 10, PositionVariance = new(1, 1), RadialAcceleration = 3, TangentialAcceleration = 4 }, 5) { EmissionRate = 0 };
        radial.AddParticle();
        Vec2 original = radial.GetParticle(0).Position;
        Vec2 direction = Vec2.Normalize(original);
        radial.Update(0.5f);
        Vec2 expectedPosition = original + (direction * 3 + new Vec2(-direction.Y, direction.X) * 4) * 0.25f;
        Near(radial.GetParticle(0).Position.X, expectedPosition.X); Near(radial.GetParticle(0).Position.Y, expectedPosition.Y);
    }

    public static void ResourcesAndRendering()
    {
        string file = Path.GetTempFileName();
        CompiledResource compiled;
        try
        {
            File.WriteAllText(file, Plist);
            compiled = new CocosParticleCompiler().Compile(new("Effect", "particles", file, new Dictionary<string, string> { ["texture"] = "Texture" }));
        }
        finally { File.Delete(file); }
        Check(compiled.Dependencies.SequenceEqual(["Texture"]), "Texture is a resource dependency");
        // Half-alpha red uses WindEngine's standard premultiplied additive equation.
        IGraphicsDriver driver = TestGraphics.Create(new TestHost());
        using RenderContext render = new(driver);
        using ResourceManager resources = new();
        resources.Register(new ImageResourceLoader(render));
        CocosParticleModule.Register(resources);
        resources.Mount(new TestCatalog("particles", [compiled, TestCatalog.Image("Texture", "images", 1, 1, [128, 0, 0, 128])]).Open());
        using (ResourceLease<ParticleAsset> lease = resources.Get<ParticleAsset>(new ResourceId("particles", "Effect")).Load())
        {
            ParticleRenderer renderer = new(render);
            Throws<InvalidOperationException>(() => resources.Unmount("particles"));
            DrawingContext graphics = render.CreateGraphics();
            ParticleDefinition d = lease.Value.Definition with { Position = new(8, 8), StartSize = 8, StartColor = new(1, 0, 0, 1) };
            ParticleSystem particles = new(d) { EmissionRate = 0 };
            particles.AddParticle();
            void Draw(ParticleSystem system)
            {
                driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
                graphics.Clear(Color.Black);
                renderer.Draw(graphics, system, lease.Value.Texture, Matrix3x2.Identity);
                driver.EndFrame();
            }
            Draw(particles);
            int red = (driver.ReadFrame()[8 * 32 + 8] >> 16) & 255;
            Check(red is >= 127 and <= 129, $"WindEngine additive red was {red}");
            ParticleSystem transparent = new(d with { StartColor = Vector4.Zero }) { EmissionRate = 0 };
            transparent.AddParticle();
            Draw(transparent);
            Check(driver.ReadFrame()[8 * 32 + 8] == unchecked((int)0xff000000), "Transparent black must not fall back to white TriVertex tint");
            ParticleSystem normal = new(d with { BlendSource = 1, BlendDestination = 771, StartColor = new(1, 0, 0, 0.5f) }) { EmissionRate = 0 };
            normal.AddParticle();
            Draw(normal);
            red = (driver.ReadFrame()[8 * 32 + 8] >> 16) & 255;
            Check(red is >= 63 and <= 65, "Premultiplied normal fade");
            graphics.PrepareForReuse();
        }
        resources.Unmount("particles");
    }

    private static void Near(float actual, float expected)
    {
        Check(MathF.Abs(actual - expected) < 0.0001f, $"Expected {expected}, got {actual}");
    }
    private static void Check(bool value, string message)
    {
        if (!value) { throw new InvalidOperationException(message); }
    }
    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); } catch (T) { return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }
}
