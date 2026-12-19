using WindEngine;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Gnm;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;

internal static class Program
{
    private static int samples, failures;
    private static int Main()
    {
        try
        {
            Console.WriteLine("GNMFX entered");
            Run();
            Console.WriteLine($"GNMFX samples={samples} failures={failures}");
            if (failures != 0) return 2;
            Console.WriteLine("GNMFX PASS");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("GNMFX FAIL " + ex);
            return 1;
        }
    }

    private static int Rgba(int r, int g, int b, int a = 255) => r | g << 8 | b << 16 | a << 24;
    private static void Check(int[] data, int x, int y, int expected, int width = 64)
    {
        ++samples;
        int actual = data[y * width + x];
        Console.WriteLine($"GNMFX pixel {x} {y} expected={expected:x8} actual={actual:x8}");
        for (int shift = 0; shift < 32; shift += 8)
        {
            if (Math.Abs((byte)(actual >> shift) - (byte)(expected >> shift)) <= 1) continue;
            ++failures;
            break;
        }
    }

    private static void Run()
    {
        using var driver = new GnmGraphicsDriver();
        using var context = new RenderContext(driver);
        var gpu = driver.RenderDevice;
        using var stream = typeof(Program).Assembly.GetManifestResourceStream("input.windfx");
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        var doc = WindFxDocument.Read(bytes);
        var techniques = doc.Techniques.Where(t => t.Passes.Count != 0).ToArray();
        if (techniques.Length != 5 || doc.Parameters.Count != 7)
            throw new InvalidDataException("Incorrect fixture layout.");
        using var definition = new RenderEffectDefinition();
        if (!definition.LoadFromMemory(bytes)) throw new InvalidDataException(definition.LastError);
        var effect = gpu.GetEffect(definition);
        Console.WriteLine($"GNMFX parsed passes={techniques.Length} backend={gpu.RenderEffectBackend}");
        string Uniform(int i) => doc.Parameters[i].Name;
        void Set(int i, float x, float y = 0, float z = 0, float w = 0) =>
            effect.SetVector4(Uniform(i), x, y, z, w);
        void Pass(int index, Action draw)
        {
            effect.SetCurrentTechnique(techniques[index].Name);
            if (effect.Begin(out var run) != 1 || !effect.PassUsesVertexShader(0) || !effect.PassUsesPixelShader(0))
                throw new InvalidOperationException($"Missing shader pair {index}.");
            effect.BeginPass(run, 0);
            draw();
            effect.EndPass(run, 0);
            effect.End(run);
            Console.WriteLine($"GNMFX queued pass={index}");
        }

        using var canvas = driver.CreateRenderTarget(64, 32);
        using var counts = driver.CreateRenderTarget(16, 8);
        using var tex = driver.CreateImage(2, 2);
        using var atlas = driver.CreateImage(16, 8);
        using var scene = driver.CreateImage(8, 8);
        using var border = driver.CreateImage(8, 8);
        driver.SetImageData(tex, Enumerable.Repeat(Rgba(64, 32, 16, 128), 4).ToArray());
        driver.SetImageData(atlas, Enumerable.Range(0, 128).Select(i => (i & 15) < 8 ?
            Rgba(48, 200, 80) : Rgba(128, 32, 96, 128)).ToArray());
        driver.SetImageData(scene, Enumerable.Range(0, 64).Select(i => i == 18 || i == 36 ?
            Rgba(0, 0, 0) : Rgba(255, 255, 255)).ToArray());
        driver.SetImageData(border, Enumerable.Range(0, 64).Select(i => (i & 7) < 5 && i / 8 < 5 ?
            Rgba(0, 255, 0) : Rgba(255, 0, 0)).ToArray());
        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        gpu.BindTargets(new RenderTargetBinding(canvas));
        gpu.Clear(Color.Transparent);
        Set(1, 8, 8, 8, 8);
        Set(2, 16, 8);
        Set(4, 0, 0, 8, 8);
        Set(5, -2, -2, 4, 4);
        Set(6, 1, 0, 0, 1);
        void Blit(Image image, int x, int y, int width, int height, DrawMode mode = DrawMode.Normal) =>
            gpu.Blt(image, x, y, new Rect(0, 0, width, height), Color.White, (int)mode);

        Pass(0, () =>
        {
            for (int i = 0; i < 3; ++i)
            {
                Set(0, i / 2f);
                Blit(tex, 4 * i, 0, 2, 2);
            }
        });
        Pass(1, () => Blit(atlas, 12, 0, 8, 8));
        gpu.BindTargets(new RenderTargetBinding(counts));
        gpu.Clear(Color.Transparent);
        Pass(2, () =>
        {
            Set(3, 3.5f, 3.5f, 1, 0);
            Blit(scene, 0, 0, 1, 1);
            Set(3, 10, 3, 1, 1);
            Blit(scene, 1, 0, 1, 1);
        });
        gpu.FillRect(new Rect(8, 0, 4, 4), new Color(96, 64, 32), 0);
        gpu.BindTargets(new RenderTargetBinding(canvas));
        Pass(3, () =>
        {
            Set(0, 0.5f);
            Set(3, 3.5f, 3.5f, 1, 0);
            Blit(counts, 20, 0, 8, 8, DrawMode.Screen);
            Set(3, 3.5f, 3.5f, 1, 1);
            Blit(counts, 28, 0, 8, 8, DrawMode.Screen);
        });
        Set(1, 5, 5, 8, 8);
        Pass(4, () => Blit(border, 36, 0, 8, 8));
        gpu.FillRect(new Rect(45, 0, 2, 2), new Color(100, 200, 255), 0);
        string sampler = techniques[0].Passes[0].Shaders.Single(s =>
            s.Backend == "gnm" && s.Stage == WindFxShaderStage.Fragment).Parameters.Single(s => s.Type == WindFxParameterType.Texture).Name;
        effect.SetTexture(sampler, tex);
        Set(0, 1);
        Pass(0, () => gpu.FillRect(new Rect(48, 0, 2, 2), Color.White, 0));
        effect.SetTexture(sampler, null);
        driver.EndFrame();
        var data = new int[64 * 32];
        driver.GetImageData(canvas, data);
        Console.WriteLine("GNMFX reading pixels");
        Check(data, 0, 0, Rgba(64, 32, 16, 128));
        Check(data, 4, 0, Rgba(96, 80, 72, 128));
        Check(data, 8, 0, Rgba(128, 128, 128, 128));
        Check(data, 15, 3, Rgba(128, 100, 96, 128));
        Check(data, 23, 3, Rgba(176, 160, 144));
        Check(data, 20, 3, 0);
        Check(data, 31, 3, 0);
        Check(data, 38, 2, Rgba(0, 255, 0));
        Check(data, 43, 7, Rgba(0, 255, 0));
        Check(data, 45, 0, Rgba(100, 200, 255));
        Check(data, 48, 0, Rgba(128, 128, 128, 128));
        driver.GetImageData(counts, data);
        Check(data, 0, 0, Rgba(7, 0, 0), 16);
        Check(data, 1, 0, Rgba(0, 0, 0), 16);
        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        gpu.BindTargets(RenderTargetBinding.Screen);
        gpu.Clear(new Color(25, 32, 63));
        gpu.BltStretched(canvas, new FRect(0, 0, 1280, 640), new Rect(0, 0, 64, 32),
            new FRect(0, 0, 1280, 720), Color.White, 0, false, false);
        driver.EndFrame();
        driver.Present();
        Console.WriteLine("GNMFX flip confirmed");
    }
}
