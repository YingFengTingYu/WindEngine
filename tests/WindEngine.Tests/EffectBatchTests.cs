using System.Runtime.CompilerServices;
using System.Text;
using WindEngine;
using WindEngine.Animation.Spine;
using WindEngine.Build;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Resources;
using WindEngine.Resources.Loaders;

internal static class EffectBatchTests
{
    private sealed class Device : TriangleBatchRenderDevice
    {
        public override bool SupportsRenderEffects => true;
        public override string RenderEffectBackend => "test";
        internal override bool UsesNativeIntegerConstants => true;
        internal int Updates;
        internal RenderEffectParameterSnapshot Constants;
        internal string Pass;
        internal bool FailDraw;
        internal readonly List<(string Pass, float Red, float Green, DrawMode Mode)> Draws = [];

        protected override void OnRenderEffectStateChanged(RenderEffectPass pass, RenderEffectParameterSnapshot parameters, RenderTargetBinding context)
        {
            Pass = pass?.Definition.Name;
            Constants = parameters;
            if (pass != null) Updates++;
        }

        public override void Clear(Color color) { }
        protected override void SubmitTriangles(Image texture, Span<TriangleVertices> triangles, int count,
            Color color, int mode, float tx, float ty, bool blend)
        {
            if (FailDraw) throw new DrawFailure();
            Draws.Add((Pass, Constants[0], Constants[1], (DrawMode)mode));
        }
    }

    private sealed class DrawFailure : Exception;

    private static byte[] Shader()
    {
        WindFxPass Pass(string name) => new()
        {
            Name = name,
            Shaders =
            [
                new() { Backend = "test", Format = "source", Stage = WindFxShaderStage.Vertex, EntryPoint = "vs", Data = new byte[] { 1 } },
                new() { Backend = "test", Format = "source", Stage = WindFxShaderStage.Fragment, EntryPoint = "ps", Data = new byte[] { 2 },
                    Parameters = [new() { Name = "Detail", Type = WindFxParameterType.Texture, Binding = 1 }] }
            ]
        };
        return WindFxDocument.Write(new()
        {
            Name = "BatchTest",
            Parameters =
            [
                new() { Name = "DarkColor", Type = WindFxParameterType.Vector4 },
                new() { Name = "Id", Type = WindFxParameterType.Int },
                new() { Name = "Detail", Type = WindFxParameterType.Texture }
            ],
            Techniques =
            [
                new() { Name = "Default", Passes = [Pass("A")] },
                new() { Name = "Multiple", Passes = [Pass("A"), Pass("B")] }
            ]
        });
    }

    public static void Parameters()
    {
        var device = new Device();
        var driver = new HeadlessGraphicsDriver(new TestHost(), device);
        using var context = new RenderContext(driver);
        using var first = new RenderEffectDefinition();
        using var second = new RenderEffectDefinition();
        Check(first.LoadFromMemory(Shader()) && second.LoadFromMemory(Shader()));
        using var texture = driver.CreateImage(1, 1);
        var effect = device.GetEffect(first);
        effect.SetVector4("DarkColor", 1, 2, 3, 4);
        using var state = new RenderEffectAutoState(null, effect);
        effect.SetVector4("DarkColor", 1, 2, 3, 4);
        effect.SetTexture("Detail", null);
        Check(device.Updates == 1);
        effect.SetFloat("DarkColor", 1);
        effect.SetVector4("DarkColor", 1, 0, 0, 0);
        Check(device.Updates == 2 && device.Constants[3] == 0);
        effect.SetVector4("DarkColor", 1, -0f, 0, 0);
        Check(device.Updates == 3 && BitConverter.SingleToInt32Bits(device.Constants[1]) == int.MinValue);

        effect.SetInt("Id", 16777216);
        effect.SetInt("Id", 16777217);
        effect.SetInt("Id", 16777217);
        Check(device.Updates == 5 && BitConverter.SingleToInt32Bits(device.Constants[4]) == 16777217);
        effect.SetTexture("Detail", texture);
        effect.SetTexture("Detail", texture);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 128; i++)
        {
            effect.SetTexture("Detail", texture);
            effect.SetInt("Id", 16777217);
            effect.SetVector4("DarkColor", 1, -0f, 0, 0);
        }
        Check(GC.GetAllocatedBytesForCurrentThread() == before && device.Updates == 6);
        texture.Lock(Rect.Empty);
        bool rejected = false;
        try { effect.SetTexture("Detail", texture); }
        catch (InvalidOperationException) { rejected = true; }
        finally { texture.Unlock(); }
        Check(rejected);
        effect.SetTexture("Detail", null);
        effect.SetTexture("Detail", null);
        Check(device.Updates == 7);

        using (var nested = new RenderEffectAutoState(null, device.GetEffect(second)))
        {
            effect.SetInt("Id", 42);
            Check(device.Updates == 8 && device.Constants[4] == 0);
        }
        effect.SetInt("Id", 42);
        Check(device.Updates == 9 && BitConverter.SingleToInt32Bits(device.Constants[4]) == 42);
    }

    public static void SpineSlots()
    {
        var device = new Device();
        var driver = new HeadlessGraphicsDriver(new TestHost(), device);
        using var context = new RenderContext(driver);
        using var manager = new ResourceManager();
        manager.Register(new BinaryResourceLoader());
        manager.Register(new ImageResourceLoader(context));
        manager.Register(new RenderEffectResourceLoader());
        manager.Register(new SpineResourceLoader());
        manager.Mount(new TestCatalog("wind.spine", [new("TwoColor", "shader", "wind.effect", 1, Shader())]).Open());
        const string skeleton = """
            {"bones":[{"name":"root"}],"slots":[
              {"name":"a","bone":"root","attachment":"dot","dark":"ff0000"},
              {"name":"b","bone":"root","attachment":"dot","dark":"ff0000","blend":"additive"},
              {"name":"c","bone":"root","attachment":"dot","dark":"00ff00"},
              {"name":"d","bone":"root","attachment":"dot"},
              {"name":"e","bone":"root","attachment":"dot","dark":"ff0000"}],
            "skins":[{"name":"default","attachments":{
              "a":{"dot":{"width":4,"height":4}},"b":{"dot":{"width":4,"height":4}},
              "c":{"dot":{"width":4,"height":4}},"d":{"dot":{"width":4,"height":4}},
              "e":{"dot":{"width":4,"height":4}}}}]}
            """;
        const string atlas = "page.png\nsize: 1,1\nfilter: Nearest,Nearest\npma: true\ndot\nbounds: 0,0,1,1\n";
        const string definition = """{"skeleton":"Skeleton","atlas":"Atlas","images":{"page.png":"Page"}}""";
        static CompiledResource Text(string id, string text, string type = "wind.binary") =>
            new(id, "character", type, 1, Encoding.UTF8.GetBytes(text));
        manager.Mount(new TestCatalog("game", [Text("Skeleton", skeleton), Text("Atlas", atlas),
            Text("Character", definition, "wind.spine"), TestCatalog.Image("Page", "texture", 1, 1, [0, 0, 0, 255])]).Open());
        using var asset = manager.Get<SpineAsset>(new ResourceId("game", "Character")).Load();
        var animation = asset.Value.CreateAnimation();
        animation.Skeleton.X = animation.Skeleton.Y = 8;
        animation.Update(0);
        using var renderer = new SpineRenderer(context, manager);
        using var scope = context.BorrowGraphics();
        renderer.Draw(scope.Graphics, animation.Skeleton);
        Check(device.Pass == null && device.Updates == 3);
        Check(device.Draws.SequenceEqual([
            ("A", 1f, 0f, DrawMode.Normal), ("A", 1f, 0f, DrawMode.Additive),
            ("A", 0f, 1f, DrawMode.Normal), (null, 0f, 0f, DrawMode.Normal), ("A", 1f, 0f, DrawMode.Normal)]));

        device.FailDraw = true;
        try { renderer.Draw(scope.Graphics, animation.Skeleton); throw new Exception("Expected draw failure."); }
        catch (DrawFailure) { Check(device.Pass == null); }
        device.FailDraw = false;
        using var shader = new SpineResources(manager).TwoColor.Load();
        device.GetEffect(shader.Value).SetCurrentTechnique("Multiple");
        device.Draws.Clear();
        renderer.Draw(scope.Graphics, animation.Skeleton);
        Check(device.Pass == null && device.Draws.Select(d => d.Pass).SequenceEqual(["A", "B", "A", "B", "A", "B", null, "A", "B"]));
    }

    private static void Check(bool condition, [CallerArgumentExpression(nameof(condition))] string expression = "")
    {
        if (!condition) throw new InvalidOperationException(expression);
    }
}
