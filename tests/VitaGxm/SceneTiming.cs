using System;
using System.Diagnostics;
using WindEngine;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Gxm;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;

// Build exactly the same workload against two local NuGet versions. Measure
// through a checked GPU readback, excluding the following display queue flip.
using var driver = new GxmGraphicsDriver();
using var context = new RenderContext(driver);
using var target = driver.CreateRenderTarget(64, 64);
var device = driver.RenderDevice;
var pixels = new int[960 * 4];
var times = new double[80];
var submits = new double[times.Length];
for (int frame = -16; frame < times.Length; frame++)
{
    int green = frame + 80;
    long start = Stopwatch.GetTimestamp();
    driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
    device.Clear(new Color(2, 7, 13));
    for (int scene = 0; scene < 24; scene++)
    {
        device.BindTargets(new RenderTargetBinding(target));
        if (scene == 0) device.Clear(Color.Transparent);
        device.FillRect(new Rect(2 * scene, 0, 2, 2), new Color(20 + 8 * scene, green, 180), 0);
        device.BindTargets(RenderTargetBinding.Screen);
        device.Blt(target, 0, 0, new Rect(0, 0, 64, 64), Color.White, 0);
        device.Blt(target, 100 + 2 * scene, 0, new Rect(2 * scene, 0, 2, 2), Color.White, 0);
    }
    driver.EndFrame();
    long submitted = Stopwatch.GetTimestamp();
    driver.ReadBackBuffer(pixels);
    if (frame >= 0)
    {
        times[frame] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        submits[frame] = Stopwatch.GetElapsedTime(start, submitted).TotalMilliseconds;
    }
    for (int i = 0; i < 24; i++)
    {
        int p = (255 << 24) | (180 << 16) | (green << 8) | (20 + i * 8);
        if (pixels[2 * i] != p || pixels[100 + 2 * i] != p)
            throw new Exception($"GXM timing pixel mismatch at frame {frame}, scene {i}");
    }
    driver.Present();
}
Array.Sort(times);
Array.Sort(submits);
Console.WriteLine($"GXM timing frames=80 pairs=24 submit_ms={(submits[39] + submits[40]) / 2:F3} median_ms={(times[39] + times[40]) / 2:F3} p90_ms={times[71]:F3}");
