using WindEngine.ResourcePacks;

namespace WindEngine.Build
{
    internal static class PlayerProjectWatch
    {
        // Watch the authoring directory, never a game installation. The active archive is
        // published by rename only after the same checks used by the interactive editor.
        internal static void Run(string project, string definition, string output)
        {
            var root = Path.GetDirectoryName(Path.GetFullPath(project));
            string destination = Path.GetFullPath(output);
            using var dirty = new AutoResetEvent(true);
            using var stop = new CancellationTokenSource();
            using var source = new FileSystemWatcher(root) { IncludeSubdirectories = true };
            using var profile = new FileSystemWatcher(Path.GetDirectoryName(Path.GetFullPath(definition)), Path.GetFileName(definition));
            void Changed(object sender, FileSystemEventArgs e)
            {
                if (!e.FullPath.StartsWith(destination, StringComparison.OrdinalIgnoreCase))
                {
                    dirty.Set();
                }
            }
            foreach (var watch in new[] { source, profile })
            {
                watch.Changed += Changed;
                watch.Created += Changed;
                watch.Renamed += Changed;
                watch.Deleted += Changed;
                watch.Error += (_, _) => dirty.Set();
                watch.EnableRaisingEvents = true;
            }
            void Cancel(object sender, ConsoleCancelEventArgs e) { e.Cancel = true; stop.Cancel(); dirty.Set(); }
            Console.CancelKeyPress += Cancel;
            try
            {
                while (dirty.WaitOne())
                {
                    while (dirty.WaitOne(250)) { }
                    if (stop.IsCancellationRequested)
                    {
                        return;
                    }

                    try
                    {
                        PlayerPackBuilder.Build(root, PackManifest.Parse(File.ReadAllText(project)),
                            GameProfile.Parse(File.ReadAllText(definition)), destination);
                        Console.WriteLine($"Published {destination}");
                    }
                    catch (Exception ex) { Console.Error.WriteLine(ex.Message); }
                }
            }
            finally { Console.CancelKeyPress -= Cancel; }
        }
    }
}
