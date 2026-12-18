using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;
using System.Runtime.InteropServices;
using WindEngine;

internal static class ComputeReadback
{
    public static void Run(RenderContext context, string effectDirectory = null)
    {
        var compute = context.ComputeDevice ?? throw new NotSupportedException("This device has no compute support.");
        using var shaderStream = effectDirectory == null
            ? typeof(ComputeReadback).Assembly.GetManifestResourceStream("Compute.windfx")
                ?? throw new InvalidOperationException("Missing compute test shaders.")
            : File.OpenRead(Path.Combine(effectDirectory, "Compute.windfx"));
        using var bytes = new MemoryStream();
        shaderStream.CopyTo(bytes);
        var document = WindFxDocument.Read(bytes.ToArray());

        const int count = 129;
        var driver = context.GraphicsDriver;
        using var pipeline = compute.CreatePipeline(document, "Double");
        using var paint = compute.CreatePipeline(document, "Paint");
        if (pipeline.WorkgroupSize != new ComputeGroupSize(64, 1, 1))
            throw new InvalidOperationException("Incorrect reflected workgroup size.");

        long initialBytes = context.Memory.BufferBytes;
        using var constants = compute.CreateBuffer(ComputeBufferKind.Constant, 16);
        using var input = compute.CreateBuffer(ComputeBufferKind.Storage, count * sizeof(uint), sizeof(uint));
        using var intermediate = compute.CreateBuffer(ComputeBufferKind.Storage, count * sizeof(uint), sizeof(uint));
        if (context.Memory.BufferBytes != initialBytes + 16 + 2 * count * sizeof(uint)) throw new Exception("Compute allocation mismatch.");
        using var first = compute.CreateBindings(pipeline, new("outputValues", intermediate), new("parameters", constants), new("inputValues", input));
        using var second = compute.CreateBindings(pipeline, new("inputValues", intermediate), new("outputValues", input), new("parameters", constants));

        uint[] values = Enumerable.Range(1, count).Select(value => (uint)value).ToArray();
        compute.WriteBuffer(input, MemoryMarshal.AsBytes(values.AsSpan()));
        compute.WriteBuffer(constants, MemoryMarshal.AsBytes<uint>(new uint[] { count, 0, 0, 0 }));
        uint groups = (count + pipeline.WorkgroupSize.X - 1) / pipeline.WorkgroupSize.X;

        using var image = compute.CreateStorageImage(4, 4);
        using var paintFirst = compute.CreateBindings(paint, new("values", intermediate), new("outputImage", image));
        using var paintSecond = compute.CreateBindings(paint, new("values", input), new("outputImage", image));
        using var target = driver.CreateRenderTarget(8, 4);
        var graphics = context.CreateGraphics(target);
        driver.BeginFrame((int)DrawMode.Normal, RenderSortMode.Deferred, RenderRasterizerMode.Default, null);
        try
        {
            graphics.Clear(Color.Black);
            compute.Dispatch(first, groups);
            compute.Dispatch(paintFirst, 1);
            graphics.DrawImage(image, 0, 0);

            compute.Dispatch(second, groups);
            compute.Dispatch(paintSecond, 1);
            graphics.DrawImage(image, 4, 0);
        }
        finally
        {
            driver.EndFrame();
        }

        // The recorded work must finish even if a bindings object is disposed before the readback submits it.
        paintSecond.Dispose();
        second.Dispose();
        byte[] result = new byte[count * sizeof(uint)];
        compute.ReadBufferAsync(input, result).AsTask().GetAwaiter().GetResult();
        ReadOnlySpan<uint> output = MemoryMarshal.Cast<byte, uint>(result);
        for (int i = 0; i < count; i++)
            if (output[i] != values[i] * 4)
                throw new InvalidOperationException($"Compute result {i}: expected {values[i] * 4}, got {output[i]}.");

        var pixels = new int[8 * 4];
        driver.GetImageData(target, pixels);
        for (int i = 0; i < pixels.Length; i++)
        {
            uint expected = i % 8 < 4 ? 0xff0000ffu : 0xff00ff00u;
            if (unchecked((uint)pixels[i]) != expected)
                throw new InvalidOperationException($"Compute-to-draw pixel {i}: expected {expected:x8}, got {pixels[i]:x8}.");
        }
        Console.WriteLine($"Compute readback and same-frame draw passed ({driver.GetType().Name}).");
    }
}
