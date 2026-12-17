using System;
using WindEngine.Graphics.Drawing;
using WindEngine;
using WindEngine.Graphics.Gxm;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;

try
{
    Console.WriteLine("GXM startup");
    using var driver = new GxmGraphicsDriver();
    using var context = new RenderContext(driver);
    var device = driver.RenderDevice;
    Console.WriteLine("GXM context ready");
#if GXM_MEMORY_STRESS
    // Hold the same six 16 MiB atlases that triggered CDRAM exhaustion in Flipside.
    static unsafe int FreeCdram()
    {
        var info = new Vita.SceKernelFreeMemorySizeInfo { size = sizeof(Vita.SceKernelFreeMemorySizeInfo) };
        if (Vita.Native.sceKernelGetFreeMemorySize(&info) < 0) throw new Exception("Free memory query failed");
        return info.size_cdram;
    }
    var atlases = new System.Collections.Generic.List<IDisposable>();
    int initial = FreeCdram();
    try
    {
        for (int i = 0; i < 6; i++)
        {
            int before = FreeCdram();
            atlases.Add(driver.CreateImage(2048, 2048));
            int after = FreeCdram();
            Console.WriteLine($"GXM atlas {i} free CDRAM {before} -> {after}");
            if (before < 16 * 1024 * 1024 && after != before)
                throw new Exception("Insufficient CDRAM budget did not select main memory");
        }
    }
    finally { foreach (var atlas in atlases) atlas.Dispose(); }
    if (FreeCdram() != initial) throw new Exception("CDRAM was not released");
#endif
    using var target = driver.CreateRenderTarget(64, 64);
    driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
    device.BindTargets(new RenderTargetBinding(target));
    device.Clear(new Color(12, 34, 56));
    device.FillRect(new Rect(4, 5, 20, 22), new Color(205, 21, 65), 0);
    device.FillRect(new Rect(31, 4, 20, 20), new Color(200, 100, 20, 128), 0);
    device.BindTargets(RenderTargetBinding.Screen);
    device.Clear(new Color(2, 7, 13));
    device.Blt(target, 7, 11, new Rect(0, 0, 64, 64), Color.White, 0);
    using var resource = typeof(Program).Assembly.GetManifestResourceStream("Sprite.windfx");
    var bytes = new byte[resource.Length];
    resource.ReadExactly(bytes);
    using var definition = new RenderEffectDefinition();
    if (!definition.LoadFromMemory(bytes)) throw new Exception(definition.LastError);
    var effect = device.GetEffect(definition);
    effect.SetTexture("tex", target);
    if (effect.Begin(out var run) != 1 || !effect.PassUsesPixelShader(0)) throw new Exception("No GXP pass");
    effect.BeginPass(run, 0);
    // The shader's named sampler must replace FillRect's white pixel.
    device.FillRect(new Rect(100, 100, 12, 12), Color.White, 0);
    effect.EndPass(run, 0);
    effect.End(run);
    device.FillRect(new Rect(126, 100, 12, 12), Color.White, 0);
    // A pane is drawn, sampled, cleared and reused within a single frame.
    device.BindTargets(new RenderTargetBinding(target));
    device.Clear(Color.Transparent);
    device.FillRect(new Rect(4, 4, 16, 16), new Color(30, 70, 170), 0);
    device.BindTargets(RenderTargetBinding.Screen);
    device.Blt(target, 150, 100, new Rect(0, 0, 64, 64), Color.White, 0);
    device.BindTargets(new RenderTargetBinding(target));
    device.ClearRect(new Rect(4, 4, 8, 8));
    device.BindTargets(RenderTargetBinding.Screen);
    device.Blt(target, 220, 100, new Rect(0, 0, 64, 64), Color.White, 0);
    driver.EndFrame();
    var pixels = new int[960 * 544];
    driver.ReadBackBuffer(pixels);
    driver.Present();
    Console.WriteLine("GXM presented");
    void Pixel(int x, int y, int r, int g, int b)
    {
        int p = pixels[y * 960 + x];
        Console.WriteLine($"pixel {x} {y} {p:x8}");
        if (Math.Abs((byte)p - r) > 2 || Math.Abs((byte)(p >> 8) - g) > 2 ||
            Math.Abs((byte)(p >> 16) - b) > 2 || (byte)(p >> 24) != 255)
            throw new Exception("Wrong GPU pixel");
    }
    Pixel(0, 0, 2, 7, 13);
    Pixel(8, 12, 12, 34, 56);
    Pixel(16, 21, 205, 21, 65);
    Pixel(42, 19, 106, 67, 38);
    Pixel(16, 66, 12, 34, 56);
    Pixel(104, 105, 12, 34, 56);
    Pixel(130, 105, 255, 255, 255);
    Pixel(151, 101, 2, 7, 13);
    Pixel(157, 107, 30, 70, 170);
    Pixel(227, 107, 2, 7, 13);
    Pixel(236, 116, 30, 70, 170);
    // Alternate a single offscreen image and the display more often than
    // one render target can accommodate. Keep earlier pixels across handles
    // and check both first use and reuse after the display queue advances.
    int[] scenes = [24, 24, 1, 7, 8, 9, 16, 17, 24];
    for (int frame = 0; frame < scenes.Length; frame++)
    {
        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        device.BindTargets(RenderTargetBinding.Screen);
        device.Clear(new Color(2, 7, 13));
        for (int i = 0; i < scenes[frame]; i++)
        {
            device.BindTargets(new RenderTargetBinding(target));
            if (i == 0) device.Clear(Color.Transparent);
            device.FillRect(new Rect(i * 2, 0, 2, 2), new Color(20 + 8 * i, 40 + 20 * frame, 180), 0);
            device.BindTargets(RenderTargetBinding.Screen);
            device.Blt(target, 8, 8, new Rect(0, 0, 64, 64), Color.White, 0);
            device.Blt(target, 100 + 2 * i, 8, new Rect(2 * i, 0, 2, 2), Color.White, 0);
        }
        device.FillRect(new Rect(220, 8, 4, 4), new Color(241, 40 + 20 * frame, 170), 0);
        driver.EndFrame();
        driver.ReadBackBuffer(pixels);
        driver.Present();
        Pixel(220, 8, 241, 40 + 20 * frame, 170);
        for (int i = 0; i < scenes[frame]; i++)
        {
            int expected = (255 << 24) | (180 << 16) | ((40 + 20 * frame) << 8) | (20 + 8 * i);
            int full = pixels[8 * 960 + 8 + 2 * i];
            int strip = pixels[8 * 960 + 100 + 2 * i];
            if (full != expected || strip != expected)
                throw new Exception($"Frame {frame}, scene {i + 1}: expected {expected:x8}, got {full:x8} and {strip:x8}");
        }
    }
    Console.WriteLine("GXM scene reuse OK");
#if GXM_MEMORY_STRESS
    using var upload = driver.CreateImage(3, 2);
    driver.SetImageData(upload, new Rect(1, 1, 1, 1), new byte[] { 31, 61, 91, 255 });
    driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
    device.Clear(new Color(1, 2, 3));
    device.Blt(upload, 10, 10, new Rect(1, 1, 1, 1), Color.White, 0);
    driver.SetImageData(upload, new Rect(1, 1, 1, 1), new ushort[] { 0xf800 });
    device.Blt(upload, 20, 10, new Rect(1, 1, 1, 1), Color.White, 0);
    // More than 65535 vertices in one frame. Keep the first and last draws visible.
    for (int i = 0; i < 11000; i++)
        device.FillRect(new Rect(i % 500, 80 + i / 500, 1, 1), new Color(23, 180, 217), 0);
    driver.EndFrame();
    driver.ReadBackBuffer(pixels);
    driver.Present();
    Pixel(0, 0, 1, 2, 3);
    Pixel(10, 10, 31, 61, 91);
    Pixel(20, 10, 255, 0, 0);
    Pixel(0, 80, 23, 180, 217);
    Pixel(499, 101, 23, 180, 217);
    Console.WriteLine("GXM CPU update and vertex paging OK");
#endif
    TextureUploads.Check(driver, pixels);
    Console.WriteLine("GXM pixels and WindFX OK");
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine(e.ToString());
    return 1;
}
