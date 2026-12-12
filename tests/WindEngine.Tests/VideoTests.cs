using WindEngine.Video;
using WindEngine.Video.Managed;
using WindEngine.Assets.Storage;
using WindEngine;
using WindEngine.Resources;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;

internal static class VideoTests
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal static void BundlePlayback()
    {
        var directory = Directory.CreateTempSubdirectory("wind-video-test-");
        try
        {
            string manifest = Path.Combine(directory.FullName, "manifest.json");
            string catalog = Path.Combine(directory.FullName, "movies.catalog");
            string code = Path.Combine(directory.FullName, "Movies.g.cs");
            string fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "video", "pattern.mp4");
            File.Copy(fixture, Path.Combine(directory.FullName, "pattern.mp4"));
            File.Copy(Path.Combine(Path.GetDirectoryName(fixture)!, "silent.mp4"), Path.Combine(directory.FullName, "silent.mp4"));
            File.WriteAllText(manifest, """
                {"package":"movies","namespace":"Game","class":"Movies","resources":[
                 {"id":"DUPLICATE","group":"clips","type":"wind.binary","source":"pattern.mp4"},
                 {"id":"INTRO","group":"clips","type":"wind.video","source":"pattern.mp4"},
                 {"id":"SILENT","group":"clips","type":"wind.video","source":"silent.mp4"}]}
                """);
            Check(WindEngine.Build.Program.Main(["bundle", manifest, catalog, "--code", code]) == 0, "pack");
            Check(File.ReadAllText(code).Contains("ResourceRef<global::WindEngine.Video.VideoClip> @INTRO"), "typed codegen");
            var audio = new TestAudioDevice();
            var graphics = TestGraphics.Create(new TestHost());
            using var app = new TestApp(graphics, audio);
            app.Initialize();
            app.Videos.Backend = new ManagedVideoBackend();
            var package = app.Resources.MountAssetCatalog("movies", "movies.catalog", new LooseAssetStorage(directory.FullName));
            var entry = package.Catalog.Resources.Single(r => r.Id == "INTRO");
            Check(entry.Location is { Zstd: false } && entry.Blob == package.Catalog.Resources[0].Blob, "seekable deduplicated blob");
            var asset = app.Resources.Get<VideoClip>(new ResourceId("movies", "INTRO"));
            using var lease = asset.Load();
            var clip = lease.Value;
            using (var left = clip.OpenRead())
            using (var right = clip.OpenRead())
            {
                Check(left is AssetReadStream && left.Length == new FileInfo(fixture).Length, "bounded bundle stream");
                left.Seek(-1, SeekOrigin.End);
                Check(right.Position == 0 && left.ReadByte() >= 0 && left.ReadByte() == -1, "independent cursors and EOF");
            }
            var before = audio.Sources.ToHashSet();
            using var player = app.Videos.Open(asset);
            var firstSource = audio.Sources.Except(before).Single();
            using var other = app.Videos.Open(asset);
            other.Seek(TimeSpan.FromSeconds(0.75));
            other.Pause();
            Check(player.Position == TimeSpan.Zero && other.Position == TimeSpan.FromSeconds(0.75), "independent playback positions");
            other.Dispose();
            Check(audio.Sources.Contains(firstSource) && audio.Sources.Count == before.Count + 1, "per-player mixer registration");
            lease.Dispose();

            float[] mix = new float[735 * 2];
            var delta = TimeSpan.FromSeconds(1d / 60);
            var pixels = new int[48 * 32];
            void Tick()
            {
                app.Tick(delta);
                if (player.Error != null) throw new Exception("Playback failed.", player.Error);
            }
            int FrameHash()
            {
                graphics.GetImageData(player.Frame, pixels);
                HashCode hash = new();
                hash.AddBytes(System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan()));
                return hash.ToHashCode();
            }

            for (int i = 0; i < 40 && player.Frame == null; i++) Tick();
            Check(player.Width == 48 && player.Height == 32 && player.Duration.TotalSeconds is > 1.45 and < 1.55, "preview and duration");
            int first = FrameHash();
            Check(pixels.Distinct().Count() > 20 && pixels.All(p => (uint)p >> 24 == 255), "decoded opaque color image");
            var surface = player.Frame;
            player.Play();
            var frames = new HashSet<int>();
            int audible = 0;
            for (int i = 0; i < 160 && player.State != VideoPlaybackState.Ended; i++)
            {
                Tick();
                frames.Add(FrameHash());
                Array.Clear(mix);
                firstSource.MixInto(mix, 735);
                for (int j = 0; j < mix.Length; j += 2)
                {
                    Check(mix[j] == mix[j + 1], "mono to stereo");
                    if (Math.Abs(mix[j]) > 0.01f) audible++;
                }
            }
            Check(frames.Count >= 16 && audible > 54000 && ReferenceEquals(surface, player.Frame), $"presentation frames={frames.Count}, audible={audible}");
            Check(player.State == VideoPlaybackState.Ended && player.Position == player.Duration, "drained B frames and audio");
            player.Play();
            Tick();
            player.Pause();
            var paused = player.Position;
            for (int i = 0; i < 3; i++) { firstSource.MixInto(mix, 735); Tick(); }
            Check(player.Position == paused && player.State == VideoPlaybackState.Paused, "pause and replay");
            player.Seek(TimeSpan.FromSeconds(1));
            for (int i = 0; i < 40 && player.Frame == null; i++) Tick();
            Check(player.Frame != null && FrameHash() != first && player.Position == TimeSpan.FromSeconds(1), "paused seek preview");
            player.Play();
            app.SetActive(false);
            Tick();
            Check(!firstSource.IsActive && player.Position == TimeSpan.FromSeconds(1), "suspension");
            app.SetActive(true);
            Tick();
            Check(firstSource.IsActive, "resume");
            player.Volume = 0;
            Array.Clear(mix);
            firstSource.MixInto(mix, 735);
            Check(mix.All(x => x == 0), "volume");
            player.Volume = 1;

            // Isolate the video service from test app drawing, device I/O, and the rest of Application.Tick.
            player.Pause();
            for (int i = 0; i < 512; i++) app.Videos.Advance(delta);
            long begin = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 4096; i++) app.Videos.Advance(delta);
            long idle = GC.GetAllocatedBytesForCurrentThread() - begin;
            player.Play();
            app.Videos.Advance(delta);
            for (int i = 0; i < 512; i++) firstSource.MixInto(mix, 735);
            begin = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 4096; i++) firstSource.MixInto(mix, 735);
            long callback = GC.GetAllocatedBytesForCurrentThread() - begin;
            Check(idle == 0 && callback == 0, $"idle={idle}, callback={callback}");
            long mixingBytes = 0;
            void Pass()
            {
                player.Stop();
                player.Play();
                for (int i = 0; i < 180 && player.State == VideoPlaybackState.Playing; i++)
                {
                    app.Videos.Advance(delta);
                    long mixStart = GC.GetAllocatedBytesForCurrentThread();
                    firstSource.MixInto(mix, 735);
                    mixingBytes += GC.GetAllocatedBytesForCurrentThread() - mixStart;
                }
                Check(player.State == VideoPlaybackState.Ended, player.Error?.ToString() ?? "end of pass");
            }
            for (int i = 0; i < 2; i++) Pass();
            mixingBytes = 0;
            begin = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10; i++) Pass();
            long active = GC.GetAllocatedBytesForCurrentThread() - begin;
            Check(mixingBytes == 0, $"mixing decoded samples allocated {mixingBytes} bytes");
            Console.WriteLine($"Video thread={Environment.CurrentManagedThreadId} paused/4096={idle}B callback/4096={callback}B active/10 clips={active}B (mixing={mixingBytes}B) distinct frames={frames.Count} audible frames={audible}");
            player.Dispose();
            Check(audio.Sources.SetEquals(before), "audio registration released");
            var silent = app.Videos.Open(app.Resources.Get<VideoClip>(new ResourceId("movies", "SILENT")));
            var node = new UiVideoNode { Player = silent };
            using var root = app.UI.AddRoot(new UiRoot(node) { DrawWithManager = true, UpdateWithManager = true });
            root.Root.UpdateViewport(0, 0, 32, 32);
            silent.IsLooping = true;
            for (int i = 0; i < 110; i++) Tick();
            Check(silent.State == VideoPlaybackState.Playing && silent.Frame != null && silent.Position.TotalSeconds is > 0 and < 1,
                silent.Error?.ToString() ?? $"UI autoplay, silent engine clock, and looping: {silent.State} at {silent.Position}");
            Check(audio.Sources.SetEquals(before), "silent video registers no audio source");
            bool colored = false;
            foreach (var pixel in graphics.ReadFrame())
                if ((pixel & 255) != (pixel >> 16 & 255)) { colored = true; break; }
            Check(colored, "UI drew the video in the framebuffer");
            node.Dispose();
            Check(silent.State == VideoPlaybackState.Disposed, "UI releases owned player");
            try { using var stream = clip.OpenRead(); throw new Exception("clip lease leaked"); }
            catch (ObjectDisposedException) { }

            using var mutedApp = new TestApp(TestGraphics.Create(new TestHost()));
            mutedApp.Initialize();
            mutedApp.Resources.MountAssetCatalog("movies", "movies.catalog", new LooseAssetStorage(directory.FullName));
            mutedApp.Videos.Backend = new ManagedVideoBackend();
            using var muted = mutedApp.Videos.Open(mutedApp.Resources.Get<VideoClip>(new ResourceId("movies", "INTRO")));
            mutedApp.Videos.Backend = null; // Existing players keep their chosen backend.
            muted.Play();
            for (int i = 0; i < 120 && muted.State == VideoPlaybackState.Playing; i++) mutedApp.Tick(delta);
            Check(muted.Frame != null && muted.State == VideoPlaybackState.Ended, "soundtrack on a host without an audio device");
        }
        finally { directory.Delete(true); }
    }
}
