using System.Runtime.CompilerServices;
using WindEngine.Mod;

namespace ExplicitGc
{
    public static class Awards
    {
        private static int detached;
        private sealed class FinalizerProbe
        {
            ~FinalizerProbe()
            {
                try { ModApi.Proceed(); }
                catch (InvalidOperationException) { detached++; }
                try { ModApi.Call("finalizer-probe"); }
                catch (InvalidOperationException) { detached++; }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference<object> Temporary() => new(new object(), trackResurrection: true);

        [ModCallback("score.award.v1")]
        public static int Award(int input)
        {
            if (input == 61)
            {
                _ = new FinalizerProbe();
                return 61;
            }
            if (input == 62)
            {
                return detached * 100 + (int)ModApi.Proceed()!;
            }

            var alive = new object();
            var weak = new WeakReference(alive, true);
            var typed = new WeakReference<object>(null);
            typed.SetTarget(alive);
            if (!weak.IsAlive || !weak.TrackResurrection || weak.Target != alive ||
                !typed.TryGetTarget(out var current) || current != alive)
            {
                throw new Exception("Weak reference identity");
            }

            int generation = GC.GetGeneration(alive);
            if (generation != GC.GetGeneration(weak) || generation < 0)
            {
                throw new Exception("Unexpected GC generation");
            }

            var temporary = Temporary();
            int count = GC.CollectionCount(0);
            GC.Collect(0);
            GC.Collect(0, GCCollectionMode.Forced);
            GC.Collect(0, GCCollectionMode.Forced, true);
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
            GC.Collect();
            if (GC.CollectionCount(0) <= count || temporary.TryGetTarget(out _) || !weak.IsAlive)
            {
                throw new Exception("Unexpected weak reference lifetime");
            }

            weak.Target = null;
            typed.SetTarget(null);
            if (weak.IsAlive || weak.Target != null || typed.TryGetTarget(out current) || current != null)
            {
                throw new Exception("Cleared weak reference still points to target");
            }

            GC.KeepAlive(alive);
            return 42;
        }
    }
}
