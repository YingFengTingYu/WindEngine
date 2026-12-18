using System.Diagnostics;
using WindEngine;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;

internal static class EffectLifetimeReadback
{
    public static void SpriteBatches(RenderContext context, RenderEffectDefinition source)
    {
        var driver = context.GraphicsDriver;
        using var target = driver.CreateRenderTarget(64, 64);
        using var detail = driver.CreateRenderTarget(2, 1);
        using var image = driver.CreateImage(1, 1);
        driver.SetImageData(image, [unchecked((int)0xff000000)]);
        using var scope = context.BorrowGraphics(target);
        var g = scope.Graphics;
        var effect = g.GetEffect(source);
        driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        g.Clear(Color.Black);
        using (var state = new RenderEffectAutoState(g, effect))
        {
            // Cross the SDL GPU vertex buffer capacity before changing the tint.
            for (int i = 0; i < 4096; i++)
            {
                effect.SetColor("DarkColor", i < 3072 ? new Color(255, 0, 0) : new Color(0, 255, 0));
                g.DrawImage(image, i % 64, i / 64);
            }
        }

        g.DrawImage(image, 2, 0);
        using (var nested = context.BorrowGraphics(detail))
        {
            nested.Graphics.Clear(new Color(0, 0, 255));
            nested.Graphics.DrawImage(image, 1, 0);
        }
        g.DrawImage(detail, 0, 0);
        driver.EndFrame();
        var pixels = new int[4096];
        driver.GetImageData(target, pixels);
        for (int i = 0; i < pixels.Length; i++)
        {
            uint expected = i switch { 0 => 0xffff0000, 1 or 2 => 0xff000000, < 3072 => 0xff0000ff, _ => 0xff00ff00 };
            if ((uint)pixels[i] != expected)
                throw new Exception($"Sprite batch pixel {i}: {pixels[i]:X8} instead of {expected:X8}.");
        }
        Console.WriteLine("PASS sprite batch rollover, tint and target changes");
    }

    public static void Run(RenderContext context, RenderEffectDefinition source, int rounds)
    {
        var device = context.RenderDevice;
        var driver = context.GraphicsDriver;
        int baseline = device.Programs.Count;
        using var target = driver.CreateRenderTarget(16, 4);
        using var image = driver.CreateImage(1, 1);
        driver.SetImageData(image, [unchecked((int)0xff000000)]);
        using var scope = context.BorrowGraphics(target);
        var graphics = scope.Graphics;
        int[] pixels = new int[64];
        var original = source.WindFx.Techniques.Single(t => t.Name == "Default");
        var passes = original.Passes;
        if (device.RenderEffectBackend == "d3d9" && passes.Count == 1 &&
            passes[0].FragmentShaders is [{ Profile: "ps_2_0" }])
        {
            // The SM2-only fixture lets us exercise real CreatePixelShader rejection.
            // A valid vertex program is deliberately offered for the pixel stage.
            // Its replacement must share the untouched copy's real SM2 cache entry.
            var pass = passes[0];
            WindFxShader rejected = new()
            {
                Stage = WindFxShaderStage.Fragment, Backend = "d3d9", Format = "d3d9-bytecode",
                Profile = "ps_3_0", EntryPoint = "Rejected", CodeKind = WindFxShaderCodeKind.Binary,
                Data = pass.VertexShaders[0].Data
            };
            passes = [new WindFxPass { Name = pass.Name, Shaders = [rejected, .. pass.Shaders] }];
        }
        var withFallback = WindFxDocument.Write(new()
        {
            Name = "SharedWithFallback",
            Parameters = source.WindFx.Parameters,
            Techniques =
            [
                new() { Name = "Default", Passes = passes, Fallback = "Fixed" },
                new() { Name = "Fixed", Passes = [new() { Name = "Fixed" }] }
            ]
        });
        var timer = Stopwatch.StartNew();

        for (int i = 0; i < rounds; i++)
        {
            using var a = new RenderEffectDefinition();
            using var b = new RenderEffectDefinition();
            if (!a.LoadFromMemory(source.Data.ToArray()) || !b.LoadFromMemory(withFallback))
                throw new InvalidDataException("Cannot read independent copies of SpineTwoColor.");
            var red = graphics.GetEffect(a);
            var green = graphics.GetEffect(b);
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            graphics.Clear(Color.Black);
            red.SetColor("DarkColor", new Color(255, 0, 0));
            green.SetColor("DarkColor", new Color(0, 255, 0));
            Draw(red, 0);
            Draw(green, 4);
            CheckPrograms(1);
            a.Dispose();
            CheckPrograms(1);
            Draw(green, 8);
            green.SetColor("DarkColor", new Color(0, 0, 255));
            Draw(green, 12);
            // Command buffers can still refer to the program and both instances' old snapshots.
            b.Dispose();
            CheckPrograms(0);
            driver.EndFrame();
            driver.GetImageData(target, pixels);
            for (int index = 0; index < pixels.Length; index++)
            {
                uint expected = (index % 16) switch { < 4 => 0xff0000ff, < 12 => 0xff00ff00, _ => 0xffff0000 };
                if ((uint)pixels[index] != expected)
                    throw new Exception($"Round {i} pixel {index}: {pixels[index]:X8} instead of {expected:X8}.");
            }
        }
        Console.WriteLine($"PASS {device.RenderEffectBackend} lifetime: {rounds} rounds, {timer.ElapsedMilliseconds} ms");

        void CheckPrograms(int expected)
        {
            if (device.Programs.Count != baseline + expected)
                throw new Exception($"Expected {expected} extra shared programs, got {device.Programs.Count - baseline}.");
        }

        void Draw(RenderEffect effect, int x)
        {
            using var state = new RenderEffectAutoState(graphics, effect);
            if (!effect.IsSupported) throw new Exception("SpineTwoColor unavailable.");
            graphics.DrawImage(image, new Rect(x, 0, 4, 4), new Rect(0, 0, 1, 1));
        }
    }
}
