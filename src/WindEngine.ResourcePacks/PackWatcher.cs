namespace WindEngine.ResourcePacks
{

    /// <summary>Watches only a host-selected list, never auto-enables new files. Pump at a safe frame boundary.</summary>
    public sealed class PackWatcher : IDisposable
    {
        private readonly ResourcePackManager manager;
        private readonly string[] paths;
        private readonly FileSystemWatcher[] watchers;
        private readonly CancellationTokenSource stop = new();
        private Task<PackSelection> pending;
        private long requested, started, changedAt;
        private bool disposed;

        public PackWatcher(ResourcePackManager manager, params string[] enabledFiles)
        {
            this.manager = manager;
            paths = enabledFiles.Select(Path.GetFullPath).ToArray();
            if (paths.Length == 0)
            {
                throw new ArgumentException("Choose at least one archive.");
            }

            watchers = new FileSystemWatcher[paths.Length];
            try
            {
                for (int i = 0; i < paths.Length; i++)
                {
                    var watch = watchers[i] = new FileSystemWatcher(Path.GetDirectoryName(paths[i]), Path.GetFileName(paths[i]));
                    watch.Changed += Changed;
                    watch.Created += Changed;
                    watch.Renamed += Changed;
                    watch.Deleted += Changed;
                    watch.Error += (_, _) => Request();
                    watch.EnableRaisingEvents = true;
                }
                Request();
            }
            catch { Dispose(); throw; }
        }

        private void Changed(object sender, FileSystemEventArgs args) => Request();
        public void Request()
        {
            Interlocked.Exchange(ref changedAt, Environment.TickCount64);
            Interlocked.Increment(ref requested);
        }

        /// <summary>Returns true on commit. A failed refresh throws once, retaining the previous view.</summary>
        public bool Pump()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (pending != null)
            {
                if (!pending.IsCompleted)
                {
                    return false;
                }

                var completed = pending;
                pending = null;
                using var selection = completed.GetAwaiter().GetResult();
                if (started == Interlocked.Read(ref requested))
                {
                    manager.Apply(selection);
                    return true;
                }
            }
            long version = Interlocked.Read(ref requested);
            if (version != started && Environment.TickCount64 - Interlocked.Read(ref changedAt) >= 250)
            {
                started = version;
                pending = manager.PrepareAsync(paths, stop.Token);
            }
            return false;
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            foreach (var watcher in watchers)
            {
                watcher?.Dispose();
            }

            stop.Cancel();
            stop.Dispose();
            if (pending != null)
            {
                _ = pending.ContinueWith(t =>
                        {
                            if (t.IsCompletedSuccessfully)
                            {
                                t.Result.Dispose();
                            }
                            else
                            {
                                _ = t.Exception;
                            }
                        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
    }
}
