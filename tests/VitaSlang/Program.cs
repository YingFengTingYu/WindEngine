using System;
using System.IO;
using WindEngine;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Gxm;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;

try
{
    using var driver = new GxmGraphicsDriver();
    using var context = new RenderContext(driver);
    var device = driver.RenderDevice;
    using var target = driver.CreateRenderTarget(64, 64);
    using var definition = new RenderEffectDefinition();
    if (!definition.LoadFromMemory(File.ReadAllBytes("/app0:/Sample.windfx"))) throw new Exception(definition.LastError);
    var effect = device.GetEffect(definition);
    Console.WriteLine("Slang resource loaded");
    driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
    device.BindTargets(new RenderTargetBinding(target));
    device.Clear(new Color(12, 34, 56));
    device.FillRect(new Rect(32, 0, 32, 64), new Color(200, 80, 40), 0);
    device.BindTargets(RenderTargetBinding.Screen);
    device.Clear(new Color(3, 7, 11));
    for (int i = 0; i < 3; i++)
    {
        string technique = i == 2 ? "Loop" : "Default";
        effect.SetCurrentTechnique(technique);
        effect.SetVector4("Gain", .5f, 1f, .25f, i == 0 ? .5f : 0);
        if (effect.GetCurrentTechniqueName() != technique || effect.Begin(out var run) != 1 ||
            !effect.PassUsesVertexShader(0) || !effect.PassUsesPixelShader(0)) throw new Exception("Missing GXP pass");
        effect.BeginPass(run, 0);
        device.Blt(target, 0, i * 64, new Rect(0, 0, 64, 64), Color.White, 0);
        effect.EndPass(run, 0);
        effect.End(run);
        Console.WriteLine($"Submitted {technique} {i}");
    }
    driver.EndFrame();
    var pixels = new int[960 * 544];
    driver.ReadBackBuffer(pixels);
    driver.Present();
    bool ok = true;
    void Check(int x, int y, int r, int g, int b)
    {
        int p = pixels[y * 960 + x];
        Console.WriteLine($"Slang pixel {x} {y} {p:x8}");
        ok &= Math.Abs((byte)p - r) <= 2 && Math.Abs((byte)(p >> 8) - g) <= 2 &&
            Math.Abs((byte)(p >> 16) - b) <= 2 && (byte)(p >> 24) == 255;
    }
    Check(100, 4, 3, 7, 11);
    Check(4, 4, 100, 80, 10);
    Check(4, 68, 6, 34, 14);
    Check(46, 68, 100, 80, 10);
    Check(4, 132, 12, 34, 56);
    Check(46, 132, 50, 20, 10);
    if (!ok) throw new Exception("GXP readback mismatch");
    Console.WriteLine("Slang GXP pixels OK");
#if VITA_SHADER_PROBE
    ShaderReadback.Run(context, "/app0:/", true);
#endif
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.ToString());
    return 1;
}
