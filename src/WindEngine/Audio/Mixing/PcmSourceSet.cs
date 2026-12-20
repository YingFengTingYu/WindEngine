#nullable enable annotations
using WindEngine.Audio.Devices;

namespace WindEngine.Audio.Mixing
{
    /// <summary>
    /// Publishes immutable source snapshots so realtime callbacks never wait on a lock.
    /// </summary>
    public sealed class PcmSourceSet
    {
        private readonly object sync = new();
        private readonly List<IPcmSource> mutableSources = [];
        private IPcmSource[] sources = [];
        public ReadOnlySpan<IPcmSource> Snapshot => Volatile.Read(ref this.sources);

        public void Add(IPcmSource source)
        {
            BclCompat.ThrowIfNull(source);
            lock (this.sync)
            {
                this.mutableSources.Add(source);
                PublishSnapshot();
            }
        }

        public void Remove(IPcmSource source)
        {
            lock (this.sync)
            {
                if (this.mutableSources.Remove(source))
                {
                    PublishSnapshot();
                }
            }
        }

        public void WithLock(Action action)
        {
            lock (this.sync)
            {
                action();
            }
        }

        public bool TryWithLock(Action action)
        {
            if (!Monitor.TryEnter(this.sync))
            {
                return false;
            }

            try
            {
                action();
                return true;
            }
            finally
            {
                Monitor.Exit(this.sync);
            }
        }

        private void PublishSnapshot()
        {
            Volatile.Write(ref this.sources, this.mutableSources.ToArray());
        }
    }
}
