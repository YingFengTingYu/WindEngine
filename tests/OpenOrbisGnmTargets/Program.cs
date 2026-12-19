using WindEngine;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Gnm;
using WindEngine.Graphics.Rendering;

internal static class Program
{
    static int Main()
    {
        try
        {
            Run();
            Console.WriteLine("GNM targets PASS");
            return 0;
        }
        catch (Exception error)
        {
            Console.WriteLine($"GNM targets FAIL {error}");
            return 1;
        }
    }

    static void Require(bool condition, string check)
    {
        if (!condition) throw new InvalidOperationException(check);
    }

    static void Run()
    {
        using var driver = new GnmGraphicsDriver();
        using var context = new RenderContext(driver);
        Require(driver.MaxColorTargets == 2, "Expected two color targets");
        using var first = driver.CreateRenderTarget(4, 2);
        using var second = driver.CreateRenderTarget(4, 2);
        using var source = driver.CreateImage(1, 1);
        using var detail = driver.CreateImage(1, 1);
        driver.SetImageData(source, [unchecked((int)0xff000000)]);
        driver.SetImageData(detail, [unchecked((int)0xff00ff00)]);
        using var definition = new RenderEffectDefinition();
        using var bytes = new MemoryStream();
        using var embedded = typeof(Program).Assembly.GetManifestResourceStream("TwoTargets.windfx");
        embedded.CopyTo(bytes);
        if (!definition.LoadFromMemory(bytes.ToArray())) throw new InvalidDataException(definition.LastError);

        using var scope = context.BorrowGraphics(first, second);
        var graphics = scope.Graphics;
        Require(graphics.Targets.TargetCount == 2 && driver.RenderDevice.CurrentTargets == graphics.Targets, "MRT binding");
        var two = graphics.GetEffect(definition);
        Require(two.IsSupported, "Missing two-target shader");
        void Begin() => driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);

        Begin();
        using (var copy = graphics.Borrow())
        {
            Require(copy.Graphics.Targets == graphics.Targets, "MRT lost on borrow");
            copy.Graphics.Clear(new Color(0, 0, 255));
            copy.Graphics.ClearRect(0, 0, 1, 1);
        }
        driver.EndFrame();
        var pixels = new int[8];
        foreach (var target in new[] { first, second })
        {
            driver.GetImageData(target, pixels);
            Require(pixels[0] == 0 && pixels.Skip(1).All(p => (uint)p == 0xffff0000), "Clear and erase");
        }

        Begin();
        using var feedback = driver.CreateImage(second, 1, 0, 1, 1);
        two.SetTexture("DetailTexture", feedback);
        bool rejected = false;
        try { using var invalid = new RenderEffectAutoState(graphics, two); }
        catch (InvalidOperationException) { rejected = true; }
        Require(rejected && driver.RenderDevice.CurrentTargets == graphics.Targets, "Secondary feedback rejection");
        two.SetTexture("DetailTexture", detail);
        using (var pass = new RenderEffectAutoState(graphics, two))
        {
            Require(!pass.IsDone, "Missing MRT pass");
            using (var copy = graphics.Borrow())
                copy.Graphics.DrawImage(source, new Rect(0, 0, 2, 2), new Rect(0, 0, 1, 1));
            two.SetTexture("DetailTexture", source);
            graphics.DrawImage(detail, new Rect(2, 0, 2, 2), new Rect(0, 0, 1, 1));
        }
        driver.EndFrame();

        var other = new int[8];
        driver.GetImageData(second, other);
        driver.GetImageData(first, pixels);
        Console.WriteLine($"GNM targets primary={pixels[0]:x8}/{pixels[3]:x8} secondary={other[0]:x8}/{other[3]:x8}");
        for (int i = 0; i < 8; ++i)
        {
            uint expected = i % 4 < 2 ? 0xff000000u : 0xff00ff00u;
            Require((uint)pixels[i] == expected && (uint)other[i] == (expected ^ 0xff00u), "MRT pixel mismatch");
        }

        Begin();
        two.SetTexture("DetailTexture", null);
        using (var pass = new RenderEffectAutoState(graphics, two))
            graphics.DrawImage(source, new Rect(0, 0, 4, 2), new Rect(0, 0, 1, 1));
        driver.EndFrame();
        driver.GetImageData(second, other);
        Require(other.All(pixel => pixel == -1), "Stale secondary binding");
        Console.WriteLine("GNM targets clear, feedback rejection and unbind passed");
    }
}
