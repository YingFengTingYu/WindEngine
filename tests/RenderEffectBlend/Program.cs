using WindEngine;
using WindEngine.Assets;

using var host = new GraphicsHost();
using var context = new RenderContext(host.CreateDriver());
var driver = context.GraphicsDriver;
using var resources = new ResourceManager();
resources.Register(new RenderEffectResourceLoader());
var storage = new LooseAssetStorage(name => typeof(GraphicsHost).Assembly.GetManifestResourceStream(name)
    ?? throw new FileNotFoundException(name));
resources.Mount(new AssetPackage("wind.spine", "spine.catalog", storage));
using var shader = resources.Get<RenderEffectDefinition>(new ResourceId("wind.spine", "TwoColor")).Load();

// GetImageData returns packed ABGR. Start each pixel at opaque gray and shade the source half red.
(DrawMode Mode, uint Pixel)[] cases =
[
    (DrawMode.Normal, 0xff000080),
    (DrawMode.Multiply, 0xff000040),
    (DrawMode.Screen, 0xff8080c0),
    (DrawMode.SourceAlphaDestinationAlpha, 0xff8080ff),
    (DrawMode.Additive, 0xff8080ff),
    (DrawMode.Multiply, 0xff000040)
];
const int cell = 8;
int width = (cases.Length + 1) * cell;
using var target = driver.CreateRenderTarget(width, cell);
using var texture = driver.CreateImage(1, 1);
driver.SetImageData(texture, [unchecked((int)0xff000000)]);
var graphics = context.CreateGraphics(target);
var effect = graphics.GetEffect(shader.Value);
driver.BeginFrame((int)DrawMode.Normal, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
graphics.Clear(new Color(128, 128, 128));
effect.SetColor("DarkColor", new Color(128, 0, 0));
using (var state = new RenderEffectAutoState(graphics, effect))
{
    if (state.IsDone) throw new InvalidOperationException("Missing SpineTwoColor GPU pass.");
    for (int i = 0; i < cases.Length; i++)
    {
        graphics.SetDrawMode(cases[i].Mode);
        graphics.DrawImage(texture, new Rect(i * cell, 0, cell, cell), new Rect(0, 0, 1, 1));
    }
    graphics.ClearRect(cases.Length * cell, 0, cell, cell);
}
driver.EndFrame();
var pixels = new int[width * cell];
driver.GetImageData(target, pixels);
for (int i = 0; i <= cases.Length; i++)
{
    uint actual = unchecked((uint)pixels[(cell / 2) * width + i * cell + cell / 2]);
    uint expected = i < cases.Length ? cases[i].Pixel : 0;
    if (actual != expected)
    {
        string operation = i < cases.Length ? cases[i].Mode.ToString() : "ClearRect";
        throw new InvalidOperationException($"{operation} returned {actual:X8}, expected {expected:X8}.");
    }
}
Console.WriteLine($"{driver.RenderDevice.RenderEffectBackend}: PASS");
