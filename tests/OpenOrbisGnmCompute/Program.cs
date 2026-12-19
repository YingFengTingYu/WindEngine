using System.Numerics;
using System.Runtime.InteropServices;
using WindEngine;
using WindEngine.Graphics.Gnm;
using WindEngine.Graphics.Rendering;
using Vec3 = System.Numerics.Vector3;

internal static class Program
{
    static int Main()
    {
        try
        {
            using var driver = new GnmGraphicsDriver();
            using var context = new RenderContext(driver);
            if (!context.Capabilities.Compute || !context.ComputeDevice.SupportsStorageImages)
                throw new InvalidOperationException("Missing compute device.");
            long initial = context.Memory.BufferBytes;
            ComputeReadback.Run(context);
            Contours(context);
            if (context.Memory.BufferBytes != initial) throw new InvalidOperationException("Leaked compute buffers.");
            Console.WriteLine("GNM compute PASS");
            return 0;
        }
        catch (Exception error)
        {
            Console.WriteLine($"GNM compute FAIL {error}");
            return 1;
        }
    }

    static void Reject<T>(Action operation) where T : Exception
    {
        try { operation(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    // Independent scalar reference for samples/ComputeShader/shaders/Contours.slang.
    static Vec3 Reference(float u, float v, float time)
    {
        static float Smooth(float a, float b, float x)
        {
            float t = Math.Clamp((x - a) / (b - a), 0, 1);
            return t * t * (3 - 2 * t);
        }
        float x = (u - .5f) * 1.78f, y = v - .5f, t = time * .65f;
        float ax = x + .34f - .16f * MathF.Sin(t), ay = y - .21f * MathF.Cos(t * .8f);
        float bx = x - .36f - .15f * MathF.Cos(t * .7f), by = y + .12f - .14f * MathF.Sin(t);
        float height = .95f * MathF.Exp(-4.5f * (ax * ax + ay * ay)) + .78f * MathF.Exp(-7 * (bx * bx + by * by));
        height += .08f * MathF.Sin(9 * x + 4 * y + t) * MathF.Cos(6 * y - t);
        float distance = MathF.Abs(height * 18 - MathF.Floor(height * 18) - .5f);
        float line = 1 - Smooth(.018f, .095f, distance);
        float glow = 1 - Smooth(.03f, .28f, distance);
        var highlight = Vec3.Lerp(new(.20f, .76f, .70f), new(.99f, .79f, .42f), Smooth(.5f, 1.1f, height));
        var color = Vec3.Lerp(new(.025f, .055f, .13f), new(.035f, .30f, .31f), Smooth(.08f, 1.05f, height));
        color += highlight * (.62f * line + .17f * glow) * Math.Clamp(height * 1.35f + .15f, 0, 1);
        return Vec3.Clamp(color, Vec3.Zero, Vec3.One) * 255;
    }

    static void Contours(RenderContext context)
    {
        const int width = 97, height = 59;
        var driver = context.GraphicsDriver;
        var compute = context.ComputeDevice;
        using var shader = typeof(Program).Assembly.GetManifestResourceStream("Contours.windfx");
        using var blob = new MemoryStream();
        shader.CopyTo(blob);
        using var program = compute.CreatePipeline(WindFxDocument.Read(blob.ToArray()), "Contours");
        using var constants = compute.CreateBuffer(ComputeBufferKind.Constant, 16);
        using var output = compute.CreateStorageImage(width, height);
        using var ordinary = driver.CreateImage(width, height);
        using var draw = compute.CreateBindings(program, new("outputImage", output), new("parameters", constants));
        Reject<ArgumentException>(() => compute.CreateBindings(program, new("outputImage", ordinary), new("parameters", constants)));
        Reject<ArgumentOutOfRangeException>(() => compute.Dispatch(draw, 0));
        Reject<ArgumentException>(() => compute.WriteBuffer(constants, new byte[12]));
        var pixels = new int[width * height];
        foreach (float time in new[] { 0f, 1.25f })
        {
            uint[] values = [width, height, BitConverter.SingleToUInt32Bits(time), 0];
            compute.WriteBuffer(constants, MemoryMarshal.AsBytes(values.AsSpan()));
            compute.Dispatch(draw, (width + 7) / 8, (height + 7) / 8);
            driver.GetImageData(output, pixels);
            int max = 0, outside = 0;
            for (int y = 0; y < height; ++y)
                for (int x = 0; x < width; ++x)
                {
                    var expected = Reference((x + .5f) / width, (y + .5f) / height, time);
                    uint actual = (uint)pixels[y * width + x];
                    int delta = Math.Max(Math.Abs((int)(actual >> 24) - 255),
                        Math.Max(Math.Abs((byte)actual - (int)MathF.Round(expected.X)),
                        Math.Max(Math.Abs((byte)(actual >> 8) - (int)MathF.Round(expected.Y)),
                            Math.Abs((byte)(actual >> 16) - (int)MathF.Round(expected.Z)))));
                    if (delta > 3) outside++;
                    max = Math.Max(max, delta);
                }
            Console.WriteLine($"GNM Contours t={time} pixels={pixels.Length} center={pixels[pixels.Length / 2]:x8} maxError={max} outside={outside}");
            if (outside != 0) throw new InvalidOperationException("Computed contours differ from CPU reference.");
        }
        output.Dispose();
        Reject<ObjectDisposedException>(() => compute.Dispatch(draw, 1));
    }
}
