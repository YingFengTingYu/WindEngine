using System.Numerics;
using HeadlessGraphicsDriver = WindEngine.HeadlessGraphicsDriver;
using WindEngine.Audio;
using WindEngine.Audio.Decoding;
using WindEngine.Audio.Interactive;
using WindEngine.Audio.Interactive.Build;
using WindEngine.Audio.Playback;
using WindEngine.Audio.Tracker;
using WindEngine.Build;
using WindEngine.Resources;

internal static class AudioBankTests
{
    private const string Definition = """
    {
      "buses": {"FX":0,"FX.Scene":0},
      "snapshots":{"Pause":{"FX":-6.02059991328,"Music":-6.02059991328}},
      "parameters":{"Speed":0},
      "tracks":{"Menu":"Theme"},
      "events":{
        "Loop":{"bus":"FX.Scene","overflow":"shared","play":{"sound":"Tone","loopCount":0}},
        "Tap":{"cooldownMs":100,"play":{"sound":"Tone"}},
        "Duck":{"duckBus":"FX","duckDb":-6.02059991328,"play":{"type":"silent","durationMs":10}},
        "Warning":{"priority":9,"play":{"sound":"Tone"}},
        "Hit":{"maxPerObject":1,"overflow":"oldest","play":{"type":"random","avoidRepeat":1,
          "items":[{"sound":"Tone"},{"sound":"Tone","weight":2}]}},
        "Later":{"actions":[{"kind":"play","delayMs":300,"play":{"sound":"Tone"}}]},
        "Foot":{"play":{"type":"switch","group":"Surface","default":"Road",
          "cases":{"Road":{"sound":"Tone"},"Mud":{"sound":"Tone","volumeDb":-6.02059991328}}}},
        "Wind":{"play":{"sound":"Tone","loopCount":0,
          "curves":[{"parameter":"Speed","property":"volumeDb","points":[[0,0],[10,-6.02059991328]]}]}}
      }
    }
    """;

    private static CompiledResource Compile(string text)
    {
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, text);
            return new AudioBankCompiler().Compile(new("Bank", "audio", file, new Dictionary<string, string>()));
        }
        finally { File.Delete(file); }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal static void Validation()
    {
        var built = Compile(Definition);
        Check(built.Dependencies.SequenceEqual(["Theme", "Tone"]), "Missing or duplicated resource dependency.");
        foreach (var invalid in new[]
        {
            """{"events":{"A":{"actions":[{"kind":"event","target":"A"}]}}}""",
            """{"events":{"A":{"play":{"type":"random","items":[]}}}}""",
            """{"events":{"A":{"play":{"sound":"x","volumeDb":0,"volumeDb":1}}}}""",
            """{"events":{"A":{"play":{"sound":"x","pitchSemitones":[3,1]}}}}""",
            """{"events":{"A":{"play":{"sound":"x","curves":[{"parameter":"x","property":"pan","points":[[1,0],[0,1]]}]}}}}""",
            """{"version":1,"nodes":{},"busParents":{"1":2,"2":1}}"""
        })
        {
            try { Compile(invalid); throw new Exception("Invalid graph was accepted: " + invalid); }
            catch (InvalidDataException) { }
        }
    }

    internal static void Voices()
    {
        using var service = new AudioService(new TestAudioDevice(), voiceLimit: 1);
        using var clip = service.LoadSound(AudioTests.Wave(8));
        using var old = clip.CreateReusableInstance();
        using var urgent = clip.CreateReusableInstance();
        Check(old.Play(false, true) && !urgent.Play(false), "Equal priority replaced an existing sound.");
        urgent.Priority = 10;
        Check(urgent.Play(false) && old.IsReleased(), "Low priority auto-releasing voice not stolen.");
        using var other = clip.CreateReusableInstance();
        other.Priority = 20;
        Check(!other.Play(false), "Explicitly owned voice stolen.");
    }

    internal static void AsyncLoad()
    {
        using var driver = new HeadlessGraphicsDriver(new TestHost());
        var device = new TestAudioDevice();
        using var app = new TestApp(driver, device);
        app.Initialize();
        app.Resources.Register(new AudioBankLoader());
        app.Resources.Mount(new TestCatalog("game", [
            new("Tone", "audio", "wind.sound", 1, AudioTests.Wave(128)),
            Compile("""{"events":{"Hi":{"play":{"sound":"Tone"}}}}""")
        ]).Open());
        var reference = app.Resources.Get<AudioBank>(new("game", "Bank"));
        var task = app.Audio.LoadBankAsync(reference);
        var timeout = System.Diagnostics.Stopwatch.StartNew();
        while (!task.IsCompleted && timeout.Elapsed < TimeSpan.FromSeconds(5)) { app.Loop.Pump(); Thread.Yield(); }
        Check(task.IsCompleted, "No progress on the owner loop.");
        var player = task.GetAwaiter().GetResult();
        Check(app.Audio.LoadBankAsync(reference, cancellation: new CancellationToken(true)).IsCanceled, "Load cancellation ignored.");
        var sound = player.Post("Hi");
        Check(sound.IsActive, "Async bank not connected.");
        app.Dispose();
        Check(!sound.IsActive && device.Sources.Count == 0, "Application shutdown leaked a bank or audio device source.");
    }

    internal static void Tracker()
    {
        var device = new TestAudioDevice();
        var decoders = MusicDecoderRegistry.CreateDefault();
        TrackerMusicDecoder.RegisterAll(decoders);
        using var audio = new AudioService(device, decoders);
        using var resources = new ResourceManager();
        resources.Register(new MusicResourceLoader(audio));
        resources.Register(new AudioBankLoader());
        var xm = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "tracker", "basic.xm"));
        resources.Mount(new TestCatalog("game", [
            new("Song", "audio", "wind.music", 1, xm, new Dictionary<string, string> { ["extension"] = "xm" }),
            Compile("""{"tracks":{"Menu":"Song"}}""")
        ]).Open());
        var reference = resources.Get<AudioBank>(new("game", "Bank"));
        using var first = audio.LoadBank(reference);
        using var second = audio.LoadBank(reference);
        Check(first.PlayMusic("Menu") && second.PlayMusic("Menu"), "Tracker track unavailable.");
        int tempo = first.CurrentTrack.BeatsPerMinute;
        Check(tempo > 0 && first.CurrentTrack.TrackerPosition != null, "Tracker state unavailable.");
        first.CurrentTrack.SetTrackerTempo(tempo + 5);
        Check(first.CurrentTrack.BeatsPerMinute == tempo + 5 && second.CurrentTrack.BeatsPerMinute == tempo,
            "Tracker playback layers share mutable state.");
        first.Dispose();
        float[] pcm = new float[8192];
        foreach (var source in device.Sources) if (source.IsActive) source.MixInto(pcm, pcm.Length / 2);
        Check(second.CurrentTrack.IsPlaying && pcm.Any(x => x != 0), "Second tracker stopped with the first.");
        second.Dispose();
        resources.Unmount("game");
        Check(device.Sources.Count == 0, "Leaked a tracker layer.");
    }

    internal static void MusicClock()
    {
        const string score = """
        {
          "version":1, "names":{"Start":10}, "media":{"clip":"ScoreBytes"},
          "events":{"10":[{"kind":"play","target":1}]},
          "nodes":{
            "1":{"kind":"musicSegment","durationMs":100,"exitMs":100,"children":[2],"tempo":1200,"beatsPerBar":2,
                 "markers":[{"id":9,"positionMs":30},{"id":7,"positionMs":20}]},
            "2":{"kind":"musicTrack","subtracks":1,"clips":[{"media":"clip","sourceDurationMs":100}]}
          }
        }
        """;
        var device = new TestAudioDevice();
        using var audio = new AudioService(device);
        using var resources = new ResourceManager();
        resources.Register(new WindEngine.Resources.Loaders.BinaryResourceLoader());
        resources.Register(new AudioBankLoader());
        resources.Mount(new TestCatalog("game", [
            new("ScoreBytes", "audio", "wind.binary", 1, AudioTests.Wave(4410)),
            Compile(score)
        ]).Open());
        using var player = audio.LoadBank(resources.Get<AudioBank>(new("game", "Bank")));
        List<AudioNotification> log = [];
        player.Notification += log.Add;
        using var playing = player.Post("Start");
        float[] pcm = new float[4500];
        foreach (var source in device.Sources) if (source.IsActive) source.MixInto(pcm, pcm.Length / 2);
        Check(log.Count == 0 && pcm.Any(s => s > .1f), "Callbacks dispatched inside mixer or no audible score.");
        audio.Update(TimeSpan.Zero);
        Check(log[0].Kind == AudioNotificationKind.Started && log.All(n => n.PlayingId == playing.Id) &&
            log.Any(n => n.Kind == AudioNotificationKind.Entry && n.Frame == 0) &&
            log.Any(n => n.Kind == AudioNotificationKind.Bar && n.Frame == 0) &&
            log.Any(n => n.Kind == AudioNotificationKind.Beat && n.Frame == 2205) &&
            log.Any(n => n.Kind == AudioNotificationKind.Marker && n.Frame == 882 && n.Marker == 7),
            "Music notifications were lost or rounded to an update boundary.");
        playing.Stop();
        Check(player.Statistics.MusicPrograms == 0, "Stopped music program still registered.");
    }

    internal static void Playback()
    {
        var device = new TestAudioDevice();
        using var audio = new AudioService(device);
        using var resources = new ResourceManager();
        resources.Register(new SoundResourceLoader(audio));
        resources.Register(new MusicResourceLoader(audio));
        resources.Register(new AudioBankLoader());
        var assets = new TestCatalog("game", [
            new("Tone", "audio", "wind.sound", 1, AudioTests.Wave(128)),
            new("Theme", "audio", "wind.music", 1, AudioTests.Wave(4410), new Dictionary<string,string>{{"extension","wav"}}),
            Compile(Definition)
        ]);
        resources.Mount(assets.Open());
        var reference = resources.Get<AudioBank>(new("game", "Bank"));
        using var player = audio.LoadBank(reference, 123);
        List<AudioNotification> log = [];
        player.Notification += log.Add;
        float[] Sample(int frames = 1)
        {
            float[] pcm = new float[frames * 2];
            foreach (var source in device.Sources) if (source.IsActive) source.MixInto(pcm, frames);
            return pcm;
        }
        void Level(float expected)
        {
            float sample = Sample()[0];
            Check(Math.Abs(sample - expected) < .0001f, $"Expected {expected}, got {sample}.");
        }
        Check(player.PlayMusic("Menu"), "Missing named track.");
        Sample(128);
        var before = player.CurrentTrack.Position;
        Check(player.PlayMusic("menu") && player.CurrentTrack.Position == before, "Menu music restarted.");
        using (var concurrent = audio.LoadBank(reference))
        {
            concurrent.MusicVolume = 0;
            Check(concurrent.PlayMusic("Menu") && concurrent.CurrentTrack.Position == TimeSpan.Zero &&
                player.CurrentTrack.Position == before, "Named music shared the same transport.");
            using (player.PushSnapshot("Pause")) Level(.25f);
            player.CurrentTrack.Pause();
            using (player.CreateObject(7)) Level(0);
            player.CurrentTrack.Resume();
        }
        Level(.5f);
        player.StopMusic(TimeSpan.FromMilliseconds(100));
        audio.Update(TimeSpan.FromMilliseconds(50));
        Level(.25f);
        audio.Update(TimeSpan.FromMilliseconds(50));
        Check(player.CurrentTrack == null, "Track not released after fade.");
        var first = player.Post("Loop");
        var second = player.Post("Loop");
        Check(first.Id == second.Id && player.Statistics.SoundGraphs == 1, "Loop not shared.");
        first.Dispose();
        Level(.5f);
        var outer = player.PushSnapshot("Pause");
        var inner = player.PushSnapshot("Pause");
        Level(.125f);
        outer.Dispose();
        Level(.25f);
        inner.Dispose();
        player.Post("Duck");
        Level(.25f);
        Sample(480);
        audio.Update();
        Level(.5f);
        audio.SoundVolume = .5;
        audio.Update();
        Level(.25f);
        audio.SoundVolume = 1;
        second.Pause();
        Level(0);
        second.Resume();
        second.Dispose();
        audio.Update();
        using var left = player.CreateObject(1);
        using var right = player.CreateObject(2);
        var active = left.Post("Wind");
        left.SetParameter("Speed", 10);
        Level(.25f);
        left.SetSpatial(new(default, -Vector3.UnitZ, Vector3.UnitY), new(Vector3.UnitX));
        Check(Sample()[0] == 0 && Sample()[1] > .24, "Spatial pan not applied.");
        left.ClearSpatial();
        left.ResetParameter("Speed");
        Level(.5f);
        active.Stop();
        left.SetSwitch("Surface", "Mud");
        left.Post("Foot");
        Level(.25f);
        Sample(150);
        audio.Update();
        var delayed = left.Post("Later");
        delayed.Pause();
        audio.Update(TimeSpan.FromSeconds(1));
        Level(0);
        delayed.Resume();
        audio.Update(TimeSpan.FromMilliseconds(290));
        Level(0);
        audio.Update(TimeSpan.FromMilliseconds(10));
        Level(.5f);
        delayed.Stop();
        var hit = left.Post("Hit");
        using var other = right.Post("Hit");
        left.Post("Hit");
        Check(!hit.IsActive && other.IsActive && player.Statistics.Stolen == 1, "Per-object arbitration.");
        player.StopAll();
        player.EventLimit = 1;
        var tap = player.Post("Tap");
        Check(player.Post("Tap") == null, "Cooldown ignored.");
        var warning = player.Post("Warning");
        Check(!tap.IsActive && player.Post("Loop") == null, "Priority ignored.");
        Sample(160);
        audio.Update();
        Check(!warning.IsActive && log.Any(n => n.PlayingId == warning.Id && n.Kind == AudioNotificationKind.Completed),
            "Missing natural completion on owner thread.");
        left.Post("Later");
        left.Dispose();
        audio.Update(TimeSpan.FromSeconds(1));
        Level(0);
        Check(player.Statistics.ScheduledActions == 0, "Disposed object retained delayed actions.");
        player.Dispose();
        resources.Unmount("game");
        Check(device.Sources.Count == 0, "Released bank left live audio device registrations.");
    }
}
