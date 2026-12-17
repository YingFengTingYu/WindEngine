using WindEngine;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Resources;
using WindEngine.Resources.Loaders;

internal static class MemoryReadback
{
    public static void Run(RenderContext context)
    {
        var driver = context.GraphicsDriver;
        var memory = context.Memory;
        memory.RefreshDeviceMemory();
        Console.WriteLine($"{context.RenderDevice.RenderEffectBackend} budget={memory.BudgetBytes} source={memory.AutomaticBudgetSource} OS={memory.DeviceMemory}");
        if (memory.BudgetBytes <= 0) throw new Exception("Missing automatic memory budget.");
        long previousOverride = memory.HasBudgetOverride ? memory.BudgetBytes : 0;
        memory.BudgetBytes = 42L << 20;
        memory.RefreshDeviceMemory();
        if (memory.BudgetBytes != (42L << 20)) throw new Exception("Device query replaced the user budget.");
        memory.BudgetBytes = previousOverride;
        long baseline = memory.UsedBytes;
        var oldPolicy = memory.DefaultResidency;
        long restored = memory.RestorationCount;
        using var resources = new ResourceManager();
        resources.Register(new ImageResourceLoader(context));
        resources.Mount(new Bitmap());
        memory.DefaultResidency = TextureResidency.OnDemand;
        using (var lease = resources.Load<Image>("test", "Page"))
        using (var view = driver.CreateImage(lease.Value, 1, 0, 1, 1))
        {
            if (view.IsResident || memory.UsedBytes != baseline) throw new Exception("Premature upload.");
            using var target = context.Capabilities.Targets.RenderToTexture ? driver.CreateRenderTarget(2, 1) : null;
            long targetBytes = target == null ? 0 : 8;
            for (int pass = 0; pass < 3; pass++)
            {
                using (var scope = context.BorrowGraphics(target))
                {
                    driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
                    scope.Graphics.Clear(Color.Black);
                    scope.Graphics.DrawImage(lease.Value, 0, 0);
                    driver.EndFrame();
                }
                int[] pixels = new int[2];
                driver.GetImageData(target ?? lease.Value, pixels);
                if ((uint)pixels[0] != 0xff0000ff || (uint)pixels[1] != 0xff00ff00)
                    throw new Exception($"Restored pixels differ: {pixels[0]:x8} {pixels[1]:x8}");
                if (!view.IsResident || memory.RestorationCount != restored + pass || memory.UsedBytes != baseline + targetBytes + 8)
                    throw new Exception($"Allocation mismatch at pass {pass}: {memory.UsedBytes - baseline} bytes");
                if (pass == 2)
                {
                    var device = (DeviceImage)view.GetRenderSource();
                    device.Lock(default);
                    memory.Trim();
                    if (!view.IsResident) throw new Exception("Locked texture evicted.");
                    device.Unlock();
                    memory.Trim();
                    if (view.Residency != TextureResidency.Pinned) throw new Exception("Writable texture evicted.");
                    break;
                }
                memory.Trim();
                if (view.IsResident || target is { IsResident: false } || memory.UsedBytes != baseline + targetBytes)
                    throw new Exception("Trim lost the target or retained the page.");
            }
        }
        memory.DefaultResidency = oldPolicy;
        if (memory.UsedBytes != baseline) throw new Exception("Leaked image storage.");
        Console.WriteLine("Memory readback PASS");
    }

    private sealed class Bitmap : IResourcePackage
    {
        public string Name => "test";
        public IReadOnlyList<ResourceDescriptor> Descriptors { get; } =
            [new(new("test", "Page"), "wind.image", 1, "test", "page.bmp")];

        public ResourcePayload Acquire(ResourceDescriptor descriptor, ResourcePayloadUsage usage = ResourcePayloadUsage.Retained)
        {
            // A single 24-bit scanline, red and green with two bytes of row padding.
            byte[] bmp = new byte[62];
            bmp[0] = 66; bmp[1] = 77; bmp[2] = 62; bmp[10] = 54; bmp[14] = 40;
            bmp[18] = 2; bmp[22] = 1; bmp[26] = 1; bmp[28] = 24;
            bmp[56] = bmp[58] = 255;
            return new(bmp);
        }

        public void Dispose() { }
    }
}
