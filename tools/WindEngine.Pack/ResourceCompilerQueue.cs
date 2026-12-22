using System.Text.Json;

namespace WindEngine.Build;

// The window includes completed results waiting for their turn to enter the bundle.
// A slow first texture cannot leave the rest of a large manifest buffered in RAM.
internal sealed class ResourceCompilerQueue(int jobs, ResourceBuildCache cache, AssetBundleBuilder bundle, BuildMemory memory) : IDisposable
{
    private readonly Queue<(Task<CompiledResource> Work, long Bytes, VariantInput Variant)> pending = new();
    private long reserved;

    internal void Atlas(JsonElement atlas, string directory)
    {
        Complete();
        if (memory != null)
        {
            long bytes = memory.Check(atlas.GetProperty("id").GetString(), memory.EstimateAtlas(atlas, directory));
            memory.Record(bytes, 1);
        }
        var variant = VariantInput.Read(atlas.GetProperty("images")[0]);
        foreach (var resource in cache.Atlas(atlas, directory))
            bundle.Add(resource, resource.Properties?.ContainsKey("atlas") == true
                ? variant : new VariantInput(WindEngine.Resources.ResourceVariant.Default, variant.Bundle));
    }

    internal void Compile(ResourceBuildInput input, IResourceCompiler compiler, bool page = false, VariantInput variant = null)
    {
        long bytes = memory?.Check(input.Id, memory.Estimate(input, compiler, page)) ?? 0;
        // Plugins and effect tools have no concurrency contract. Tiles must keep
        // streaming one page at a time, even when the cache is disabled.
        if (jobs == 1 || compiler is not (BundleImageCompiler or PassthroughCompiler or
            FontCompiler or FontStyleCompiler or LocalizationCompiler))
        {
            Complete();
            memory?.Record(bytes, 1);
            foreach (var result in cache.Compile(input, compiler, page))
                bundle.Add(result, variant);
            return;
        }

        if (pending.Count == jobs) PublishNext();
        if (memory?.BudgetBytes is long budget && reserved > budget - bytes)
        {
            memory.MemoryWaits++;
            while (reserved > budget - bytes) PublishNext();
        }
        reserved = checked(reserved + bytes);
        memory?.Record(reserved, pending.Count + 1);
        var work = cache.Compile(input, compiler, page);
        pending.Enqueue((Task.Run(() =>
        {
            try { return work.Single(); }
            catch (Exception error) { throw new InvalidDataException($"Failed to compile {input.Id}: {error.Message}", error); }
        }), bytes, variant));
    }

    private void PublishNext()
    {
        var next = pending.Dequeue();
        bundle.Add(next.Work.GetAwaiter().GetResult(), next.Variant);
        reserved -= next.Bytes;
    }

    internal void Complete()
    {
        while (pending.Count > 0) PublishNext();
    }

    public void Dispose()
    {
        // On failure, finish outstanding atomic writes before unloading plugins
        // or removing a temporary directory. Preserve the original exception.
        if (pending.Count == 0) return;
        try { Task.WaitAll(pending.Select(item => item.Work).ToArray()); }
        catch (AggregateException) { }
    }
}
