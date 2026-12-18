using System;
using System.IO;
using System.Collections.Generic;
using WindEngine;
using WindEngine.Assets;
using WindEngine.Assets.Storage;
using WindEngine.Graphics.Drawing;
using WindEngine.Resources;
using WindEngine.Graphics.Rendering;

internal static class ShaderReadback
{
    public static void Run(RenderContext context, string directory, bool loops)
    {
        RenderEffectDefinition Load(string file)
        {
            var definition = new RenderEffectDefinition();
            if (!definition.LoadFromMemory(File.ReadAllBytes(Path.Combine(directory, file + ".windfx"))))
                throw new InvalidDataException(definition.LastError);
            return definition;
        }

        using var managed = Load("ManagedShaders");
        using var sample = loops ? Load("Sample") : null;
        Run(context, managed, sample);
    }

    public static ResourceLease<RenderEffectDefinition> LoadEffect(ResourceManager resources, string id)
        => resources.Get<RenderEffectDefinition>(new ResourceId("wind.tests.effects", id)).Load();

    public static void RunCatalog(RenderContext context, ResourceManager resources, string catalog)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(catalog))!;
        var storage = new LooseAssetStorage(name => File.OpenRead(Path.Combine(directory, name)));
        resources.Mount(new AssetPackage("wind.tests.effects", Path.GetFileName(catalog), storage));
        using var managed = LoadEffect(resources, "ManagedShaders");
        using var sample = LoadEffect(resources, "Sample");
        using var sprite = LoadEffect(resources, "Sprite");
        using var batch = LoadEffect(resources, "Batch");
        using var mesh = LoadEffect(resources, "Mesh");
        Run(context, managed.Value, sample.Value, sprite.Value, batch.Value, mesh.Value);
    }

    private static void Run(RenderContext context, RenderEffectDefinition managed, RenderEffectDefinition sample,
        RenderEffectDefinition sprite = null, RenderEffectDefinition batch = null, RenderEffectDefinition mesh = null)
    {
        bool additionalEffects = sprite != null;
        var driver = context.GraphicsDriver;
        const int width = 128, height = 32, size = 4, columns = width / size;
        using var target = driver.CreateRenderTarget(width, height);
        using var texture = driver.CreateImage(1, 1);
        using var reverse = driver.CreateImage(1, 1);
        using var dark = driver.CreateImage(1, 1);
        // Distinguish wrong coordinate banks, constant UVs and swapped axes.
        using var grid = driver.CreateImage(size, size);
        var texels = new int[size * size];
        for (int i = 0; i < texels.Length; i++)
            texels[i] = unchecked((int)0xff800000) | ((i / size + 1) * 32 << 8) | (i % size + 1) * 32;
        driver.SetImageData(grid, texels);
        driver.SetImageData(texture, [unchecked((int)0xffc08040)]);
        driver.SetImageData(reverse, [unchecked((int)0xff4080c0)]);
        driver.SetImageData(dark, [unchecked((int)0xff402010)]);
        var scope = context.BorrowGraphics(target);
        try
        {
            var graphics = scope.Graphics;

            List<(string, int, int, int)> expected = [];
            var effect = graphics.GetEffect(managed);
            driver.BeginFrame(0, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
            graphics.Clear(Color.Black);
            effect.SetFloat("Strength", .5f);
            effect.SetMatrix("Transform",
                0, 1, 0, 0,
                0, 0, 1, 0,
                1, 0, 0, 0,
                0, 0, 0, 1);
            effect.SetVector2("Bias", 16f / 255, 32f / 255);
            Draw("Default", 80, 128, 48);
            Draw("Right", 192, 64, 128);
            Draw("Index", 0, 255, 255);
            Draw("Vertex", 128, 191, 64);
            Draw("Truncate", 64, 128, 32);
            Draw("VectorTruncate", 64, 128, 64);
            Draw("VectorTruncate", 0, 128, 255, 0xff4080c0);
            Draw("VectorTruncate", 128, 0, 255, 0xff402010);
            Draw("Trig", 128, 255, 128);
            Draw("Remainder", 64, 96, 128);
            Draw("Roots", 128, 64, 128);
            Draw("Exponents", 128, 64, 64);
            Draw("Vector", 153, 204, 128);
            Draw("Ramp", 128, 255, 64);
            Draw("Normal", 128, 128, 64);
            Draw("Optics", 77, 243, 128);
            Draw("SparseMix", 110, 48, 128);
            Draw("SparseMix", 110, 112, 128, 0xff4080c0);
            Draw("Project", 221, 128, 93);
            Draw("Project", 128, 221, 93, 0xff4080c0);
            Draw("Project", 128, 64, 31, 0xff402010);
            Draw("CastChain", 64, 191, 128);
            Draw("CastChain", 191, 64, 128, 0xff4080c0);
            Draw("CastChain", 0, 64, 0, 0xff402010);
            Draw("DirectUv", 32, 32, 128);
            Draw("SwappedUv", 32, 32, 128);
            Draw("Shared", 24, 60, 128); // texel (1, 2) tinted by (3/8, 5/8)
            // Uniform-only work must observe a new value even within the same frame.
            effect.SetFloat("Strength", .25f);
            Draw("Roots", 64, 45, 180);
            Draw("Ramp", 40, 0, 64);
            effect.SetFloat("Strength", .5f);
            Draw("Branch", 128, 192, 64);
            Draw("Branch", 32, 64, 96, 0xff4080c0);
            Draw("Gradient", 64, 128, 192);
            Draw("Gradient", 192, 128, 64, 0xff4080c0);
            Draw("Returns", 128, 192, 64, 0xff4080c0);
            Draw("Returns", 192, 64, 128);
            Draw("Returns", 16, 32, 128, 0xff402010);

            if (sample != null)
            {
                effect.SetInt("Iterations", 0);
                Draw("IntLoop", 0, 16, 32);
                effect.SetInt("Iterations", 3);
                Draw("IntLoop", 32, 16, 32);
                Draw("Swap", 128, 64, 192);
                Draw("Nested", 96, 16, 32);
                effect.SetInt("Iterations", 4);
                Draw("Nested", 191, 16, 32);
                effect.SetInt("Iterations", 6);
                Draw("IntLoop", 128, 16, 32);
                Draw("Swap", 64, 128, 192);

                if (additionalEffects)
                {
                    // Include both sides of each early-exit boundary in the FL 9.x arithmetic variant.
                    effect.SetInt("Iterations", -1);
                    Draw("IntLoop", 0, 16, 32);
                    Draw("Nested", 0, 16, 32);
                    Draw("Swap", 64, 128, 192);
                    effect.SetInt("Iterations", 1);
                    Draw("IntLoop", 0, 16, 32);
                    effect.SetInt("Iterations", 2);
                    Draw("IntLoop", 32, 16, 32);
                    effect.SetInt("Iterations", 7);
                    effect.SetFloat("Strength", 0);
                    Draw("IntLoop", 0, 16, 32);
                    effect.SetFloat("Strength", .125f);
                    Draw("IntLoop", 32, 16, 32);
                    effect.SetFloat("Strength", .13f);
                    Draw("IntLoop", 128, 16, 32);
                    effect.SetFloat("Strength", .51f);
                    Draw("IntLoop", 255, 16, 32);
                }

                effect = graphics.GetEffect(sample);
                effect.SetVector4("Gain", .5f, 1, .25f, 0);
                Draw("Default", 32, 128, 48);
                Draw("Loop", 64, 128, 192);
                Draw("Loop", 48, 32, 16, 0xff4080c0);
                effect.SetVector4("Gain", 0, .5f, 0, 0);
                Draw("Loop", 32, 64, 96);
                effect.SetVector4("Gain", 0, 0, 0, 0);
                Draw("Loop", 0, 0, 0);
                if (additionalEffects)
                {
                    effect.SetVector4("Gain", 0, .55f, 0, 0);
                    Draw("Loop", 48, 96, 144);
                    effect.SetVector4("Gain", 0, -.75f, 0, 0);
                    Draw("Loop", 0, 0, 0);
                }
            }

            if (additionalEffects)
            {
                effect = graphics.GetEffect(sprite);
                Draw("Default", 64, 128, 192);
                effect.SetTexture("tex", reverse);
                Draw("Default", 192, 128, 64);
                effect.SetTexture("tex", null);
                Draw("Default", 64, 128, 192);

                effect = graphics.GetEffect(batch);
                effect.SetFloat("TextureEnabled", 0);
                Draw("Default", 255, 255, 255);
                effect.SetFloat("TextureEnabled", 1);
                Draw("Default", 64, 128, 192);

                effect = graphics.GetEffect(mesh);
                effect.SetVector4("Row0", 1, 0, 0, 0);
                effect.SetVector4("Row1", 0, 1, 0, 0);
                effect.SetVector4("Row2", 0, 0, 1, 0);
                effect.SetVector4("Row3", 0, 0, 0, 1);
                effect.SetVector4("Tint", .5f, 1, .25f, 1);
                effect.SetVector4("UvRegion", 0, 0, 1, 1);
                effect.SetVector4("Sampling", 0, 0, 0, 0);
                Draw("Default", 32, 128, 48);
                effect.SetVector4("Sampling", 0, 1, 1, 0);
                Draw("Default", 96, 128, 16, 0xff4080c0);
                effect.SetVector4("Sampling", 1.25f, 0, 0, 0);
                Draw("Default", 0, 0, 0);
            }

            static (int, int) Region(int index) => (index % columns * size, index / columns * size);

            void Draw(string technique, int red, int green, int blue, uint input = 0xffc08040)
            {
                bool useGrid = technique is "DirectUv" or "SwappedUv" or "Shared";
                var source = useGrid ? grid : input switch
                {
                    0xffc08040 => texture, 0xff4080c0 => reverse, 0xff402010 => dark,
                    _ => throw new ArgumentOutOfRangeException(nameof(input))
                };
                if (!effect.IsTechniqueSupported(technique))
                    throw new InvalidOperationException($"Unsupported {effect.Definition.WindFx.Name}/{technique}.");
                effect.SetCurrentTechnique(technique);
                using (var state = new RenderEffectAutoState(graphics, effect))
                {
                    if (state.IsDone || effect.GetCurrentTechniqueName() != technique)
                        throw new InvalidOperationException($"Missing shader technique {technique}.");
                    var (x, y) = Region(expected.Count);
                    if (y + size > height) throw new InvalidOperationException("Shader readback target is full.");
                    int extent = useGrid ? size : 1;
                    graphics.DrawImage(source, new Rect(x, y, size, size), new Rect(0, 0, extent, extent));
                }
                expected.Add((technique == "Default" ? effect.Definition.WindFx.Name : technique, red, green, blue));
            }

            driver.EndFrame();
            var pixels = new int[width * height];
            driver.GetImageData(target, pixels);
            int failures = 0;
            for (int i = 0; i < expected.Count; i++)
            {
                var (technique, r, g, b) = expected[i];
                var (x, y) = Region(i);
                for (int j = 0; j < size * size; j++)
                {
                    // Half of a Gradient tile samples computed UVs, the rest uses the uniform color.
                    var (red, green, blue) = technique switch
                    {
                        "Gradient" when j % size < size / 2 => (16, 32, 128),
                        "DirectUv" => (r * (j % size + 1), g * (j / size + 1), b),
                        "SwappedUv" => (r * (j / size + 1), g * (j % size + 1), b),
                        _ => (r, g, b)
                    };
                    int p = pixels[x + j % size + (y + j / size) * width];
                    if (Math.Abs((byte)p - red) > 1 || Math.Abs((byte)(p >> 8) - green) > 1 ||
                        Math.Abs((byte)(p >> 16) - blue) > 1 || (byte)(p >> 24) != 255)
                    {
                        Console.WriteLine($"{technique} [{i}] ({j % size}, {j / size}) got {p:X8}, expected FF{blue:X2}{green:X2}{red:X2}.");
                        failures++;
                        break;
                    }
                }
            }
            if (failures > 0) throw new Exception($"{failures} managed shader readbacks failed.");
            Console.WriteLine($"PASS {expected.Count} managed shader pixel checks");
        }
        finally { scope.Dispose(); }
    }
}
