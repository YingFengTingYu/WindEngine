namespace WindEngine.Samples;

// This game assembly depends only on WindEngine and its Spine module.
public sealed class UnitySampleGame : App
{
    private Font title;
    private DeviceImage pixels;
    private ResourceLease<RenderEffectDefinition> shader;
    private RenderEffect twoColor;
    public UnitySampleGame(AppHostServices host) : base(host) { SpineModule.Register(this); RunWhenInactive = true; }
    protected override void OnInitialize()
    {
        title = Fonts.Create(42);
        var textures = (Assets.IAssetTextureDriver)Render.GraphicsDriver;
        pixels = textures.CreateAssetTexture("rgba8888", [new Assets.AssetMip(1, 2, 0, 8, 4)],
            new byte[] { 255, 0, 0, 255, 0, 0, 0, 255 });
        shader = new SpineResources(Resources).TwoColor.Load();
        twoColor = Render.RenderDevice.GetEffect(shader.Value);
        twoColor.SetColor("DarkColor", new Color(0, 255, 0));
    }
    protected override void OnDraw(Graphics graphics, double interpolation)
    {
        graphics.Clear(new Color(24, 36, 54));
        graphics.SetFont(title);
        graphics.SetColor(Color.White);
        graphics.DrawString("WindEngine · Unity", 60, 112);
        graphics.DrawString("Windows GPU · 中文", 60, 175);
        graphics.DrawImage(pixels, new Rect(60, 240, 140, 160), new Rect(0, 0, 1, 2));
        using var pass = new RenderEffectAutoState(graphics, twoColor);
        if (pass.IsDone || !pass.PassUsesVertexShader || !pass.PassUsesPixelShader)
            throw new InvalidOperationException("The Spine two-color shader is missing.");
        graphics.DrawImage(pixels, new Rect(240, 240, 140, 160), new Rect(0, 1, 1, 1));
    }
    protected override void OnDispose() { pixels?.Dispose(); shader?.Dispose(); title?.Dispose(); }
}
