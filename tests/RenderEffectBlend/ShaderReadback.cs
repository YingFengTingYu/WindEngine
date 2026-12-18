using System;
using System.IO;
using System.Collections.Generic;
using WindEngine;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;

internal static class ShaderReadback
{
    public static void Run(RenderContext context, string directory, bool loops)
    {
        var driver = context.GraphicsDriver;
        const int width = 128, height = 32, size = 4, columns = width / size;
        using var target = driver.CreateRenderTarget(width, height);
        using var texture = driver.CreateImage(1, 1);
        using var reverse = driver.CreateImage(1, 1);
        using var dark = driver.CreateImage(1, 1);
        driver.SetImageData(texture, [unchecked((int)0xffc08040)]);
        driver.SetImageData(reverse, [unchecked((int)0xff4080c0)]);
        driver.SetImageData(dark, [unchecked((int)0xff402010)]);
        using var scope = context.BorrowGraphics(target);
        var graphics = scope.Graphics;

        RenderEffectDefinition Load(string file)
        {
            var definition = new RenderEffectDefinition();
            if (!definition.LoadFromMemory(File.ReadAllBytes(Path.Combine(directory, file + ".windfx"))))
                throw new InvalidDataException(definition.LastError);
            return definition;
        }

        using var managed = Load("ManagedShaders");
        using var sample = loops ? Load("Sample") : null;
        List<(string Technique, int R, int G, int B)> expected = [];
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

        if (loops)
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

            effect = graphics.GetEffect(sample);
            effect.SetVector4("Gain", .5f, 1, .25f, 0);
            Draw("Default", 32, 128, 48);
            Draw("Loop", 64, 128, 192);
            Draw("Loop", 48, 32, 16, 0xff4080c0);
            effect.SetVector4("Gain", 0, .5f, 0, 0);
            Draw("Loop", 32, 64, 96);
            effect.SetVector4("Gain", 0, 0, 0, 0);
            Draw("Loop", 0, 0, 0);
        }

        static (int X, int Y) Region(int index) => (index % columns * size, index / columns * size);

        void Draw(string technique, int red, int green, int blue, uint input = 0xffc08040)
        {
            var source = input switch
            {
                0xffc08040 => texture, 0xff4080c0 => reverse, 0xff402010 => dark,
                _ => throw new ArgumentOutOfRangeException(nameof(input))
            };
            effect.SetCurrentTechnique(technique);
            using (var state = new RenderEffectAutoState(graphics, effect))
            {
                if (state.IsDone || effect.GetCurrentTechniqueName() != technique)
                    throw new InvalidOperationException($"Missing shader technique {technique}.");
                var (x, y) = Region(expected.Count);
                if (y + size > height) throw new InvalidOperationException("Shader readback target is full.");
                graphics.DrawImage(source, new Rect(x, y, size, size), new Rect(0, 0, 1, 1));
            }
            expected.Add((technique, red, green, blue));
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
                var (red, green, blue) = technique == "Gradient" && j % size < size / 2 ? (16, 32, 128) : (r, g, b);
                int p = pixels[x + j % size + (y + j / size) * width];
                if (Math.Abs((byte)p - red) > 1 || Math.Abs((byte)(p >> 8) - green) > 1 ||
                    Math.Abs((byte)(p >> 16) - blue) > 1 || (byte)(p >> 24) != 255)
                {
                    Console.WriteLine($"{technique} [{i}] got {p:X8}, expected FF{blue:X2}{green:X2}{red:X2}.");
                    failures++;
                    break;
                }
            }
        }
        if (failures > 0) throw new Exception($"{failures} managed shader readbacks failed.");
        Console.WriteLine($"PASS {expected.Count} managed shader pixel checks");
    }
}
