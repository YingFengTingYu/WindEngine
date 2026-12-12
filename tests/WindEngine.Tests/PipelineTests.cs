using WindEngine.Animation.Spine;
using WindEngine.Animation.Spine.Build;
using WindEngine.Resources.Loaders;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Text;
using System.Text.Json;
using WindEngine;
using WindEngine.Resources;
using WindEngine.Build;

internal static class PipelineTests
{
    public static void Compression()
    {
        byte[] pixels = new byte[128 * 256 * 4];
        new Random(731).NextBytes(pixels.AsSpan(0, pixels.Length / 2));
        for (int offset = 3; offset < pixels.Length / 2; offset += 4)
        {
            pixels[offset] = 255;
        }

        pixels.AsSpan(0, pixels.Length / 2).CopyTo(pixels.AsSpan(pixels.Length / 2));
        byte[] resident = new byte[200_000];
        new Random(917).NextBytes(resident.AsSpan(0, 100_000));
        resident.AsSpan(0, 100_000).CopyTo(resident.AsSpan(100_000));
        CompiledResource[] resources = [TestCatalog.Image("Texture", "large", 128, 256, pixels), new("Data", "large", "wind.binary", 1, resident)];
        var compressed = new TestCatalog("compressed", resources);
        var uncompressed = new TestCatalog("compressed", resources, false);
        Check(compressed.StoredBytes < uncompressed.StoredBytes * 0.8, "Zstandard must reduce repeated resident and GPU data.");
        IGraphicsDriver driver = TestGraphics.Create(new TestHost());
        using RenderContext render = new(driver);
        using ResourceManager manager = new();
        manager.Register(new ImageResourceLoader(render));
        manager.Register(new BinaryResourceLoader());
        manager.Mount(compressed.Open());
        var imageRef = manager.Get<Image>(new ResourceId("compressed", "Texture"));
        // In synchronous mode a zero budget advances one entry, so every acquired
        // dependency boundary is exercised deterministically.
        manager.BackgroundPreparation = false;
        bool completed = false;
        for (int cancelAt = 0; !completed && cancelAt < 128; cancelAt++)
        {
            using var reservation = imageRef.BeginGroupPreload();
            for (int pass = 0; pass < cancelAt && !completed; pass++)
                completed = reservation.Advance(TimeSpan.Zero);
        }
        Check(completed, "A canceled physical group must be immediately reusable at every pass boundary.");
        manager.BackgroundPreparation = true;
        using (var interrupted = imageRef.BeginGroupPreload()) interrupted.Advance(TimeSpan.Zero);
        using (var restarted = imageRef.BeginGroupPreload())
            Check(restarted.Advance(TimeSpan.FromSeconds(10)), "A canceled worker group must be reusable and finish within the supplied budget.");
        using (ResourceLease<Image> image = manager.Get<Image>(new ResourceId("compressed", "Texture")).Load())
        {
            using (ResourceLease<BinaryResource> bytes = manager.Get<BinaryResource>(new ResourceId("compressed", "Data")).Load())
            {
                Check(bytes.Value.Bytes.Span.SequenceEqual(resident), "Resident decompression must span multiple input/output chunks.");
                DrawingContext graphics = render.CreateGraphics();
                driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
                graphics.DrawImage(image.Value, 0, 0);
                driver.EndFrame();
                for (int index = 0; index < 32; index++)
                {
                    int offset = index * 4;
                    int expected = unchecked((int)0xFF000000) | (pixels[offset] << 16) | (pixels[offset + 1] << 8) | pixels[offset + 2];
                    Check(driver.ReadFrame()[index] == expected, "GPU decompression must preserve data across the full image.");
                }

                graphics.PrepareForReuse();
            }
        }

        manager.Unmount("compressed");
    }

    public static void Images()
    {
        string directory = Path.Combine(Path.GetTempPath(), "wind-pipeline-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            // Uncompressed TGA fixture: red, blue, and half-transparent red. No source artwork is needed.
            byte[] tga = new byte[18 + 12];
            tga[2] = 2;
            tga[12] = 3;
            tga[14] = 1;
            tga[16] = 32;
            tga[17] = 0x28;
            new byte[]
            {
                0,
                0,
                255,
                255,
                255,
                0,
                0,
                255,
                0,
                0,
                255,
                128
            }.CopyTo(tga, 18);
            string source = Path.Combine(directory, "pixels.tga");
            File.WriteAllBytes(source, tga);
            using JsonDocument atlas = JsonDocument.Parse("""{"id":"Ui","group":"atlas","maxSize":16,"images":[{"id":"Icon","source":"pixels.tga"}]}""");
            List<CompiledResource> resources = new(AtlasCompiler.Compile(atlas.RootElement, directory));
            var pageMip = resources.Single(r => r.Image != null).Image.Mips[0];
            if (!System.Numerics.BitOperations.IsPow2(pageMip.Width) || !System.Numerics.BitOperations.IsPow2(pageMip.Height))
                throw new Exception("Atlas page dimensions must be powers of two.");
            BundleImageCompiler compiler = new("rgba8888");
            resources.Add(compiler.Compile(new("Direct", "direct", source, new Dictionary<string, string>())));
            resources.Add(new("Encoded", "encoded", "wind.image", 1, tga));
            IGraphicsDriver driver = TestGraphics.Create(new TestHost());
            using RenderContext render = new(driver);
            using ResourceManager manager = new();
            manager.Register(new ImageResourceLoader(render));
            manager.Mount(new TestCatalog("images", resources).Open());
            DrawingContext graphics = render.CreateGraphics();
            foreach (string id in new[]
            {
                "Direct",
                "Icon",
                "Encoded"
            }

            )
            {
                using ResourceLease<Image> lease = manager.Get<Image>(new ResourceId("images", id)).Load();
                driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
                graphics.Clear(new Color(0, 0, 0, 0));
                graphics.DrawImage(lease.Value, 0, 0);
                driver.EndFrame();
                Check(driver.ReadFrame()[0] == unchecked((int)0xFFFF0000), id + ": red channel");
                Check(driver.ReadFrame()[1] == unchecked((int)0xFF0000FF), id + ": blue channel");
                Check(driver.ReadFrame()[2] == unchecked((int)0x80800000), id + ": premultiplied alpha");
            }

            manager.Unmount("images");
            graphics.PrepareForReuse();
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    public static void SpineContract()
    {
        var registry = new CompilerRegistry();
        new SpineBuildPlugin().Register(registry);
        var loader = new SpineResourceLoader();
        var compiler = registry.Get("wind.spine", 1);
        Check(compiler.Type == loader.Type && compiler.FormatVersion == loader.FormatVersion,
            "Compiled Spine resources must remain readable by the runtime loader.");
        Check(compiler.CSharpType == "global::" + typeof(SpineAsset).FullName,
            "Generated Spine resource references must resolve to the runtime type.");
        Check(typeof(SpineAsset).Assembly.GetName().Name == "WindEngine.Animation.Spine" &&
              typeof(SpineBuildPlugin).Assembly.GetName().Name == "WindEngine.Animation.Spine.Build" &&
              typeof(SpineResources).Namespace == typeof(SpineAsset).Namespace &&
              typeof(global::Spine.Animation).Namespace == "Spine",
            "The runtime, plugin, generated API and upstream Spine types must retain their public identities.");
    }

    public static void Spine()
    {
        string skeleton = """{"bones":[{"name":"root"}],"slots":[{"name":"slot","bone":"root","attachment":"red"}],"skins":[{"name":"default","attachments":{"slot":{"red":{"width":8,"height":8}}}}],"animations":{"idle":{}}}""";
        string atlas = "page.png\nsize: 1,1\nfilter: Nearest,Nearest\npma: true\nred\nbounds: 0,0,1,1\n";
        string definition = """{"skeleton":"Skeleton","atlas":"Atlas","images":{"page.png":"Page"}}""";
        CompiledResource Text(string id, string value, string type = "wind.binary") => new(id, "character", type, 1, Encoding.UTF8.GetBytes(value));
        var packed = new TestCatalog("game", [Text("Skeleton", skeleton), Text("Atlas", atlas), Text("Character", definition, "wind.spine"), TestCatalog.Image("Page", "texture", 1, 1, [255, 0, 0, 255])]);
        IGraphicsDriver driver = TestGraphics.Create(new TestHost());
        using RenderContext render = new(driver);
        using ResourceManager manager = new();
        manager.Register(new BinaryResourceLoader());
        manager.Register(new ImageResourceLoader(render));
        manager.Register(new RenderEffectResourceLoader());
        SpineModule.Register(manager);
        manager.Mount(packed.Open());
        using (ResourceLease<SpineAsset> lease = manager.Get<SpineAsset>(new ResourceId("game", "Character")).Load())
        {
            SpineAnimation animation = lease.Value.CreateAnimation();
            animation.SetAnimation("idle", true);
            animation.Skeleton.X = 8;
            animation.Skeleton.Y = 8;
            animation.Update(1f / 60);
            using SpineRenderer renderer = new(render, manager);
            DrawingContext graphics = render.CreateGraphics();
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            graphics.Clear(Color.Black);
            renderer.Draw(graphics, animation.Skeleton);
            driver.EndFrame();
            Check(driver.ReadFrame()[8 * 32 + 8] == unchecked((int)0xFFFF0000), "Spine atlas attachment must render through resource dependencies.");
            graphics.PrepareForReuse();
        }

        manager.Unmount("game");
    }

    private static void Check(bool value, string message)
    {
        if (!value)
        {
            throw new InvalidOperationException(message);
        }
    }
}
