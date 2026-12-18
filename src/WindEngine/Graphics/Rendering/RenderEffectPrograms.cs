using System;
using System.Collections.Generic;
using System.Threading;

namespace WindEngine.Graphics.Rendering;

// One immutable program identity per device. Texture assignments, current parameters,
// technique selection and command snapshots always belong to the individual pass.
internal sealed class RenderEffectProgram
{
    internal readonly WindFxShader Vertex;
    internal readonly WindFxShader Fragment;
    internal readonly IReadOnlyList<WindFxParameter> Layout;
    internal int References;
    internal bool Retired => Volatile.Read(ref References) == 0;

    internal RenderEffectProgram(WindFxShader vertex, WindFxShader fragment, IReadOnlyList<WindFxParameter> layout)
    {
        Vertex = vertex;
        Fragment = fragment;
        Layout = layout;
    }
}

internal sealed class RenderEffectPrograms
{
    // Compare content once on first use. All backend dictionaries then use identity,
    // including when the same program was loaded from different resource packages.
    private readonly Dictionary<RenderEffectProgram, RenderEffectProgram> programs = new(new ProgramComparer());
    private int retired;
    internal int Count { get { lock (programs) return programs.Count; } }

    internal RenderEffectProgram Acquire(WindFxShader vertex, WindFxShader fragment, IReadOnlyList<WindFxParameter> layout)
    {
        var key = new RenderEffectProgram(vertex, fragment, layout);
        lock (programs)
        {
            if (!programs.TryGetValue(key, out var program))
            {
                program = key;
                programs.Add(key, key);
            }
            program.References++;
            return program;
        }
    }

    // Disposal can happen on a resource-loading thread. Only the render thread
    // may drain its own native caches, after encoding any outstanding draws.
    internal void Release(RenderEffectProgram program)
    {
        lock (programs)
        {
            if (--program.References != 0) return;
            programs.Remove(program);
            Volatile.Write(ref retired, 1);
        }
    }

    internal bool TakeRetired() => Volatile.Read(ref retired) != 0 && Interlocked.Exchange(ref retired, 0) != 0;

    internal static void Collect<TKey, TValue>(Dictionary<TKey, TValue> cache,
        Func<TKey, RenderEffectProgram> programOf, Action<TValue> release)
    {
        List<TKey> keys = null;
        foreach (var key in cache.Keys)
            if (programOf(key)?.Retired == true) (keys ??= []).Add(key);
        if (keys == null) return;
        foreach (var key in keys)
        {
            var value = cache[key];
            cache.Remove(key);
            release(value);
        }
    }

    private sealed class ProgramComparer : IEqualityComparer<RenderEffectProgram>
    {
        public int GetHashCode(RenderEffectProgram program)
        {
            // Only a bucket selector. Compare the entire payload and binding layout below.
            return unchecked((Hash(program.Vertex) * 397 ^ Hash(program.Fragment)) * 397 ^ program.Layout.Count);
        }

        private static int Hash(WindFxShader shader)
        {
            var bytes = shader.Data.Span;
            int result = shader.EntryPoint.GetHashCode() ^ bytes.Length;
            int stride = Math.Max(1, bytes.Length / 32);
            for (int i = 0; i < bytes.Length; i += stride)
                result = unchecked(result * 31 + BclCompat.ReadAt(bytes, i));
            return result;
        }

        public bool Equals(RenderEffectProgram a, RenderEffectProgram b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a.Layout.Count != b.Layout.Count || !Same(a.Vertex, b.Vertex) || !Same(a.Fragment, b.Fragment))
                return false;
            for (int i = 0; i < a.Layout.Count; i++)
            {
                var x = a.Layout[i];
                var y = b.Layout[i];
                if (x.Name != y.Name || x.Type != y.Type || x.Semantic != y.Semantic) return false;
            }
            return true;
        }

        private static bool Same(WindFxShader a, WindFxShader b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a.Stage != b.Stage || a.CodeKind != b.CodeKind || a.Format != b.Format ||
                a.EntryPoint != b.EntryPoint || a.Profile != b.Profile || a.Backend != b.Backend ||
                a.Parameters.Count != b.Parameters.Count || !a.Data.Span.SequenceEqual(b.Data.Span)) return false;
            for (int i = 0; i < a.Parameters.Count; i++)
            {
                var x = a.Parameters[i];
                var y = b.Parameters[i];
                if (x.Name != y.Name || x.Type != y.Type || x.Semantic != y.Semantic ||
                    x.Binding != y.Binding || x.Space != y.Space || x.Offset != y.Offset ||
                    x.Size != y.Size || x.WriteOnly != y.WriteOnly) return false;
            }
            return true;
        }
    }
}
