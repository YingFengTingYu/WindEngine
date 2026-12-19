using System;
using WindEngine;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Gxm;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;

internal static class Multisampling
{
    private static void Require(bool valid, string message)
    {
        if (!valid) throw new Exception("GXM MSAA " + message);
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception($"GXM MSAA expected {typeof(T).Name}");
    }

    internal static void Check(GxmGraphicsDriver driver, RenderEffect effect)
    {
        var context = driver.Context;
        var memory = context.Memory;
        Require(context.Capabilities.Targets.Msaa4x == FeatureSupport.Limited, "capability");
        long initial = memory.RenderTargetBytes;
        int free = FreeCdram();
        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        // Odd sizes at tile and screen boundaries exercise row padding and split readbacks.
        foreach (var (w, h) in new[] { (67, 43), (257, 131), (480, 272), (963, 549) })
        {
            Scene(driver, w, h);
            Require(memory.RenderTargetBytes == initial && FreeCdram() == free, "release");
        }
        Reuse(driver, effect);
        Reject<ArgumentOutOfRangeException>(() => context.CreateSceneRenderTarget(0, 1, true));
        Reject<NotSupportedException>(() => context.CreateSceneRenderTarget(4097, 1, true));
        using (var wide = context.CreateSceneRenderTarget(2049, 8, true))
            Require(wide is { RequestedSampleCount: 4, ActualSampleCount: 1 }, "sample texture size fallback");
        try
        {
            memory.BudgetBytes = memory.UsedBytes + 64 * 64 * 4;
            using var limited = context.CreateSceneRenderTarget(64, 64, true);
            Require(limited is { RequestedSampleCount: 4, ActualSampleCount: 1 }, "budget fallback");
            driver.RenderDevice.BindTargets(new RenderTargetBinding(limited));
            driver.RenderDevice.Clear(new Color(21, 43, 65));
            var pixel = new int[1];
            driver.GetImageData(limited, pixel);
            Require((uint)pixel[0] == 0xff412b15, "fallback pixel");
            driver.RenderDevice.BindTargets(RenderTargetBinding.Screen);
        }
        finally { memory.BudgetBytes = 0; }
        driver.EndFrame();
        Require(memory.RenderTargetBytes == initial && FreeCdram() == free, "fallback release");
        Console.WriteLine("GXM MSAA reuse, WindFX, release and 4/1 fallback OK");
    }

    internal static unsafe int FreeCdram()
    {
        var info = new Vita.SceKernelFreeMemorySizeInfo { size = sizeof(Vita.SceKernelFreeMemorySizeInfo) };
        if (Vita.Native.sceKernelGetFreeMemorySize(&info) < 0) throw new Exception("Free memory query failed");
        return info.size_cdram;
    }

    private static void Scene(GxmGraphicsDriver driver, int w, int h)
    {
        var context = driver.Context;
        var device = driver.RenderDevice;
        using var single = context.CreateSceneRenderTarget(w, h);
        long before = context.Memory.RenderTargetBytes;
        context.Memory.RefreshDeviceMemory();
        long budget = context.Memory.AutomaticBudgetBytes;
        using var msaa = context.CreateSceneRenderTarget(w, h, true);
        long mapped = context.Memory.RenderTargetBytes - before;
        Require(msaa is { RequestedSampleCount: 4, ActualSampleCount: 4 } && single.ActualSampleCount == 1, "sample counts");
        Require(mapped >= 36L * w * h && (w != 67 || mapped == 163840), $"mapped bytes {mapped}");
        context.Memory.RefreshDeviceMemory();
        // Vita3K reports whole MiB. The automatic budget retains 75% of that pool.
        Require(Math.Abs(context.Memory.AutomaticBudgetBytes - budget) < 768 * 1024, "CDRAM budget drift");
        Reject<NotSupportedException>(() => msaa.Lock(new Rect(0, 0, 1, 1)));
        Reject<NotSupportedException>(() => driver.SetImageData(msaa, new int[1]));

        void Triangle(DeviceImage target, bool mirror)
        {
            device.BindTargets(new RenderTargetBinding(target));
            device.Clear(Color.Black);
            int X(int x) => mirror ? w - x : x;
            var triangle = new TriangleVertices[1];
            triangle[0][0] = new(X(1), 2, 0, 0);
            triangle[0][1] = new(X(w - 2), 4, 0, 0);
            triangle[0][2] = new(X(3), h - 2, 0, 0);
            device.BltTriangles(null, triangle, 1, new FRect(0, 0, w, h), Color.White, 0, 0, 0, false);
        }
        var baseline = new int[w * h];
        var resolved = new int[w * h];
        Triangle(single, false);
        Triangle(msaa, false);
        Reject<InvalidOperationException>(() => device.Blt(msaa, 0, 0, new Rect(0, 0, 1, 1), Color.White, 0));
        driver.GetImageData(msaa, resolved);
        driver.GetImageData(single, baseline);
        int q1 = 0, q2 = 0, q3 = 0;
        for (int i = 0; i < resolved.Length; i++)
        {
            if ((uint)baseline[i] is not (0xff000000 or 0xffffffff))
                throw new Exception($"GXM MSAA baseline {baseline[i]:x8} at {i % w},{i / w}");
            int p = resolved[i], r = (byte)p;
            Require((uint)p == (0xff000000 | r * 0x010101L), "resolved alpha or color");
            if (r is 63 or 64) q1++;
            else if (r is 127 or 128) q2++;
            else if (r is 191 or 192) q3++;
            else if (r is not (0 or 255)) throw new Exception($"GXM MSAA invalid coverage {p:x8} at {i}");
        }
        Console.WriteLine($"GXM MSAA {w}x{h} bytes={mapped} partial=0/{q1 + q2 + q3} quarters={q1},{q2},{q3}");
        Require(q1 > 0 && q2 > 0 && q3 > 0 && q1 + q2 + q3 >= h &&
            resolved[6 * w + 6] == -1 && (uint)resolved[^1] == 0xff000000, "coverage");

        // Sample immediately after another draw with no CPU synchronization in between.
        Triangle(msaa, true);
        device.BindTargets(new RenderTargetBinding(single));
        Span<TriVertex> quad = stackalloc TriVertex[4]
            { new(0, 0, 0, 0), new(w, 0, 1, 0), new(0, h, 0, 1), new(w, h, 1, 1) };
        device.BltTexturedQuad(msaa, quad, new FRect(0, 0, w, h), Color.White, -1, 0, 0, false);
        driver.GetImageData(single, baseline);
        driver.GetImageData(msaa, resolved);
        Require(baseline.AsSpan().SequenceEqual(resolved), "sampled pixels differ from readback");
        int left = h / 2 * w + 4, right = h / 2 * w + w - 5;
        Require((uint)resolved[left] == 0xff000000 && resolved[right] == -1, "stale resolve");

        // A third draw must not return the previous capture, even for a sub-image.
        device.BindTargets(new RenderTargetBinding(msaa));
        device.Clear(new Color(2, 7, 13));
        using var corner = driver.CreateImage(msaa, w - 2, h - 2, 2, 2);
        var pixels = new int[4];
        driver.GetImageData(corner, pixels);
        foreach (int p in pixels) Require((uint)p == 0xff0d0702, $"repeated sub-image readback {p:x8}");
        driver.GetImageData(msaa, resolved);
        foreach (int p in resolved) Require((uint)p == 0xff0d0702, "incomplete full readback");
        device.BindTargets(RenderTargetBinding.Screen);
        driver.EndFrame();
        driver.Present();
        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        Triangle(msaa, false);
        driver.GetImageData(msaa, resolved);
        Require(resolved[left] == -1 && (uint)resolved[right] == 0xff000000,
            $"cross-frame reuse {resolved[left]:x8}/{resolved[right]:x8}");
        device.BindTargets(RenderTargetBinding.Screen);
    }

    private static void Reuse(GxmGraphicsDriver driver, RenderEffect effect)
    {
        var device = driver.RenderDevice;
        using var target = driver.Context.CreateSceneRenderTarget(64, 32, true);
        using var output = driver.CreateRenderTarget(64, 32);
        using var texel = driver.CreateImage(1, 1);
        driver.SetImageData(texel, [unchecked((int)0xff937151)]);
        for (int i = 0; i < 10; i++)
        {
            device.BindTargets(new RenderTargetBinding(target));
            if (i == 0)
            {
                device.Clear(Color.Transparent);
                effect.SetTexture("tex", texel);
                Require(effect.Begin(out var run) == 1, "WindFX begin");
                effect.BeginPass(run, 0);
                device.FillRect(new Rect(0, 0, 8, 8), Color.White, 0);
                effect.EndPass(run, 0);
                effect.End(run);
            }
            device.FillRect(new Rect(2 * i, 12, 2, 2), new Color(200, 100, 20, 128), 0);
            device.BindTargets(new RenderTargetBinding(output));
            device.Blt(target, 0, 0, new Rect(0, 0, 64, 32), Color.White, -1);
        }
        var pixels = new int[64 * 32];
        driver.GetImageData(output, pixels);
        Require((uint)pixels[0] == 0xff937151 && pixels[^1] == 0, "WindFX and transparent clear");
        for (int i = 0; i < 20; i++) Require((uint)pixels[12 * 64 + i] == 0x800a3264, "premultiplied scene reuse");
        device.BindTargets(RenderTargetBinding.Screen);
    }
}
