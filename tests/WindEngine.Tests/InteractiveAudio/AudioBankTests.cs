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
        string file = Path.GetTempFileName();
        try
        {
            var compiler = new AudioBankCompiler();
            string Generate(string json)
            {
                File.WriteAllText(file, json);
                var input = new ResourceBuildInput("Bank", "audio", file, new Dictionary<string, string>());
                var symbols = compiler.GetSymbols(input).Select(s => ("Bank", s)).ToList();
                return ResourceCodeGenerator.GenerateWithSymbols("demo", "Demo", "Content",
                    [("Bank", compiler.CSharpType)], symbols, null, false);
            }
            string code = Generate(Definition);
            Check(code.Contains("@BankEvents") && code.Contains("AudioEventId(" + AudioEventPlayer.EventId("Foot") + "u)")
                && code.Contains("@BankParameters") && code.Contains("AudioParameterId(" + AudioEventPlayer.EventId("Speed") + "u)"),
                "Named audio IDs were not emitted.");
            Check(Generate("""{"nodes":{},"names":{"UI.Click":21}}""").Contains("@UI_Click = new global::WindEngine.Audio.Interactive.AudioEventId(21u)"),
                "Generated aliases must retain their numeric IDs.");
            try
            {
                Generate("""{"events":{"UI.Click":{},"UI_Click":{}}}""");
                throw new Exception("Ambiguous generated ID accepted.");
            }
            catch (InvalidDataException) { }
        }
        finally { File.Delete(file); }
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
        var cache = new AudioBankLoader();
        app.Resources.Register(cache);
        app.Resources.Mount(new TestCatalog("game", [
            new("Tone", "audio", "wind.sound", 1, AudioTests.Wave(128)),
            Compile("""{"events":{"Hi":{"play":{"sound":"Tone"}}},"loading":{"Tone":"onDemand"}}""")
        ]).Open());
        var reference = app.Resources.Get<AudioBank>(new("game", "Bank"));
        var task = app.Audio.LoadBankAsync(reference);
        var timeout = System.Diagnostics.Stopwatch.StartNew();
        while (!task.IsCompleted && timeout.Elapsed < TimeSpan.FromSeconds(5)) { app.Loop.Pump(); Thread.Yield(); }
        Check(task.IsCompleted, "No progress on the owner loop.");
        var player = task.GetAwaiter().GetResult();
        var tone = app.Resources.Get<SoundClip>(new("game","Tone"));
        Check(tone.CaptureResidency().LastLoadOrder == 0, "Async bank eagerly read deferred sound.");
        var prepared = player.PrepareMediaAsync("Tone");
        timeout.Restart();
        while (!prepared.IsCompleted && timeout.Elapsed < TimeSpan.FromSeconds(5)) { app.Loop.Pump(); Thread.Yield(); }
        Check(prepared.IsCompleted, "No media preload progress.");
        prepared.GetAwaiter().GetResult();
        Check(cache.CachedPcmBytes > 0, "Missing prepared sound.");
        Check(app.Audio.LoadBankAsync(reference, cancellation: new CancellationToken(true)).IsCanceled, "Load cancellation ignored.");
        var sound = player.Post("Hi");
        Check(sound.IsActive && cache.CacheHits == 1, "Async bank not connected.");
        app.Dispose();
        Check(!sound.IsActive && device.Sources.Count == 0, "Application shutdown leaked a bank or audio device source.");
    }

    internal static void Deferred()
    {
        var device = new TestAudioDevice();
        using var audio = new AudioService(device);
        using var resources = new ResourceManager();
        var cache = new AudioBankLoader { PcmCacheBudgetBytes = 1024 };
        resources.Register(cache);
        resources.Register(new AudioStreamLoader());
        resources.Register(new SoundResourceLoader(audio));
        var bank = Compile("""
        {"events":{"One":{"play":{"sound":"Tone"}}},"tracks":{"Song":"Long"},
         "loading":{"Tone":"onDemand","Long":"streaming"}}
        """);
        Check(bank.Dependencies.Count == 2 && bank.Properties.ContainsKey("wind.deferredDependencies"),
            "Deferred media lost its dependency metadata.");
        var ogg = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "audio", "ogg-endian.ogg"));
        resources.Mount(new TestCatalog("game", [
            new("Tone", "audio", "wind.sound", 1, AudioTests.Wave(128)),
            new("Long", "audio", "wind.audioStream", 1, ogg, new Dictionary<string, string> { ["extension"] = ".ogg" }),
            bank, bank with { Id = "Second" }
        ], compress: false).Open());
        using var a = audio.LoadBank(resources.Get<AudioBank>(new("game", "Bank")));
        using var b = audio.LoadBank(resources.Get<AudioBank>(new("game", "Second")));
        var tone = resources.Get<SoundClip>(new("game", "Tone"));
        var file = resources.Get<AudioStream>(new("game", "Long"));
        Check(cache.CachedPcmBytes == 0 && tone.CaptureResidency().LeaseCount == 0 &&
            file.CaptureResidency().LeaseCount == 0, "Eager media acquisition.");
        var one = a.Post("One");
        var two = b.Post("One");
        Check(cache.CacheHits == 1 && cache.CachedPcmBytes > 0, "PCM not shared across banks.");
        cache.PcmCacheBudgetBytes = 0;
        a.ReleaseWhenIdle();
        Check(a.Post("One") == null && one.IsActive, "Draining interrupted an active voice.");
        float[] Render(int frames)
        {
            var pcm = new float[2 * frames];
            foreach (var source in device.Sources) if (source.IsActive) source.MixInto(pcm, frames);
            return pcm;
        }
        Check(cache.CachedPcmBytes == 0 && Render(200)[0] == 1, "Eviction interrupted playback.");
        audio.Update(TimeSpan.Zero);
        Check(!one.IsActive && !two.IsActive && resources.Get<AudioBank>(new("game","Bank")).CaptureResidency().LeaseCount == 0,
            "Drained bank still resident.");
        Check(b.PlayMusic("Song") && file.CaptureResidency().LeaseCount == 1, "Stream not leased.");
        Check(Render(4096).Any(x => x != 0), "Silent stream.");
        var pos = b.CurrentTrack.Position;
        b.SetMusicPaused(true);
        Check(Render(2048).All(x => x == 0) && b.CurrentTrack.Position == pos, "Pause moved streamed cursor.");
        b.SetMusicPaused(false);
        Render(18000);
        Check(b.StreamUnderruns == 1, "Missing underrun.");
        audio.Update();
        Check(Render(4096).Any(x => x != 0), "Stream did not recover after starvation.");
        b.StopMusic();
        Check(file.CaptureResidency().LeaseCount == 0, "Stream lease retained.");
        b.Dispose();
        resources.Unmount("game");
        Check(device.Sources.Count == 0, "Leaked audio stream.");
    }

    internal static void Budgets()
    {
        using var audio = new AudioService(new TestAudioDevice());
        using var resources = new ResourceManager();
        resources.Register(new AudioBankLoader());
        resources.Register(new SoundResourceLoader(audio));
        resources.Mount(new TestCatalog("game", [
            new("Tone", "audio", "wind.sound", 1, AudioTests.Wave(128)),
            new("Bad", "audio", "wind.sound", 1, new byte[40]),
            Compile("""
            {"loading":{"Bad":"onDemand"},"events":{
              "Other":{"bus":"FX.Other","play":{"sound":"Tone"}},
              "Delayed":{"actions":[{"kind":"play","delayMs":10,"play":{"sound":"Bad"}}]}
            }}
            """) with { Id = "Extra" },
            Compile("""
            {"busLimits":{"FX":2},"events":{
              "Pair":{"bus":"FX.Player","priority":10,"play":{"type":"layer","items":[{"sound":"Tone"},{"sound":"Tone"}]}},
              "One":{"bus":"FX.Enemy","play":{"sound":"Tone"}},
              "UI":{"bus":"UI","priority":20,"play":{"sound":"Tone"}}
            }}
            """)
        ]).Open());
        var bank = resources.Get<AudioBank>(new("game","Bank"));
        using var a = audio.LoadBank(bank);
        using var b = audio.LoadBank(bank);
        a.VoiceBudget.Limit = 3;
        for (ulong id = 1; id <= 256; id++) a.RegisterGameObject(id);
        Check(a.CaptureDiagnostics().PreparedObjects == 1, "Idle emitter allocated playback graphs.");
        var one = a.Post("One");
        var two = b.Post("One");
        var pair = a.Post("Pair");
        var diag = a.CaptureDiagnostics();
        Check(diag.SoundVoices == 2 && diag.BusReservations["FX"] == 2 &&
            audio.DescribeAudio().Any(line => line.Contains("Reserved 2/3")), "Missing diagnostic voices and bus reservations.");
        Check(!one.IsActive && !two.IsActive && pair.IsActive && b.VoiceBudget.Reserved == 2,
            "Parent bus did not arbitrate layered child buses across players.");
        Check(b.Post("One") == null && pair.IsActive, "Lower priority replaced a layered event.");
        b.ObjectVoiceLimit = 1;
        using var obj = b.CreateObject();
        Check(obj.Post("Pair") == null && pair.IsActive, "Impossible admission stole an existing event.");
        var ui = obj.Post("UI");
        Check(b.VoiceBudget.Reserved == 3, "Shared graph budget differs across players.");
        using var ui2 = a.Post("UI");
        Check(!pair.IsActive && ui.IsActive && ui2.IsActive && a.VoiceBudget.Reserved == 2,
            "Global priority arbitration failed.");
        a.StopAll();
        b.StopAll();
        Check(a.VoiceBudget.Reserved == 0, "Stopped audio retained capacity.");
        using var other = audio.LoadBank(resources.Get<AudioBank>(new("game","Extra")));
        a.Dispose();
        b.ObjectVoiceLimit = 2;
        var both = b.Post("Pair");
        Check(both is { IsActive: true } && other.Post("Other") == null, "Another bank bypassed a shared bus limit.");
        b.Dispose();
        var x = other.Post("Other");
        var y = other.Post("Other");
        var z = other.Post("Other");
        Check(x.IsActive && y.IsActive && z.IsActive, "An unloaded bank retained its bus limit.");
        other.StopAll();
        List<AudioNotification> log = [];
        other.Notification += log.Add;
        var delayed = other.Post("Delayed");
        try { other.Update(TimeSpan.FromMilliseconds(20)); throw new Exception("Invalid delayed media accepted."); }
        catch (InvalidDataException) { }
        other.Update(TimeSpan.Zero);
        Check(!delayed.IsActive && other.VoiceBudget.Reserved == 0 &&
            log.Any(n => n.PlayingId == delayed.Id && n.Kind == AudioNotificationKind.PreparationFailed),
            "Delayed load failure lost the notification or leaked a reservation.");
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
            Compile("""{"tracks":{"Menu":"Song","Next":"Song"}}""")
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
        var original = second.CurrentTrack;
        var (order, row) = original.TrackerPosition.Value;
        Check(second.QueueMusicAtRow("Next", order, row), "Failed to arm tracker change.");
        audio.Update();
        Check(original != second.CurrentTrack && second.CurrentTrack.IsPlaying, "Tracker row cue did not switch.");
        second.Dispose();
        resources.Unmount("game");
        Check(device.Sources.Count == 0, "Leaked a tracker layer.");
    }

    internal static void NamedMusic()
    {
        var device = new TestAudioDevice();
        using var audio = new AudioService(device);
        using var resources = new ResourceManager();
        resources.Register(new AudioBankLoader());
        resources.Register(new WindEngine.Resources.Loaders.BinaryResourceLoader());
        resources.Register(new SoundResourceLoader(audio));
        var bank = Compile("""
        {
          "parameters":{"Intensity":0},"parameterRanges":{"Intensity":[0,1]},
          "loading":{"Stem":"onDemand"},
          "events":{
            "Ambience":{"bus":"FX","play":{"sound":"Tone","loopCount":0}},
            "Voice":{"duckBus":"FX","duckDb":-12.04119982656,"duckAttackMs":100,"duckReleaseMs":100,
                     "play":{"type":"silent","durationMs":1000}},
            "Battle":{"bus":"Music","play":{"type":"musicSwitch","group":"Scene","state":true,
              "sync":"beat","default":"Calm",
              "cases":{
                "Calm":{"type":"musicSegment","tempo":1200,"durationMs":200,
                  "markers":{"Early":20},"tracks":[{"media":"Stem","curves":[
                    {"parameter":"Intensity","property":"volumeDb","points":[[0,0],[1,-6.02059991328],[2,-20]]}
                  ]}]},
                "Rush":{"type":"musicPlaylist","loopCount":0,"items":[
                  {"type":"musicSegment","tempo":1200,"durationMs":100,"tracks":[{"media":"Stem"},{"media":"Stem"}]}]}
              },
              "stingers":{"Win":{"sync":"immediate","segment":{"type":"musicSegment","durationMs":10,"tracks":[{"media":"Stem"}]}}}
            }}
          }
        }
        """);
        resources.Mount(new TestCatalog("game", [
            new("Tone", "audio", "wind.sound", 1, AudioTests.Wave(256)),
            new("Stem", "audio", "wind.binary", 1, AudioTests.Wave(8820)), bank
        ]).Open());
        using var p = audio.LoadBank(resources.Get<AudioBank>(new("game","Bank")));
        List<AudioNotification> log = [];
        p.Notification += log.Add;
        float Sample(int count = 1)
        {
            float[] pcm = new float[count * 2];
            foreach (var source in device.Sources) if (source.IsActive) source.MixInto(pcm, count);
            return pcm[0];
        }
        void Level(double expected) => Check(Math.Abs(Sample() - expected) < .0002, $"Incorrect mix, expected {expected}.");
        using var loop = new WindEngine.App.AppLoop();
        using var ambient = loop.Enter();
        var preload = p.PrepareMediaAsync("Stem");
        var timeout = System.Diagnostics.Stopwatch.StartNew();
        while (!preload.IsCompleted && timeout.Elapsed < TimeSpan.FromSeconds(5)) { loop.Pump(); Thread.Yield(); }
        Check(preload.IsCompleted, "Named music layer preload stalled.");
        preload.GetAwaiter().GetResult();
        Check(p.CaptureDiagnostics().CachedPcmBytes is > 0 and <= ScoreDecoder.PageFrames * 4,
            "Named layer preloading must cache at most one PCM page.");
        var intensity = new AudioParameterId(AudioEventPlayer.EventId("Intensity"));
        using var score = p.Post(new AudioEventId(AudioEventPlayer.EventId("Battle")));
        Level(.5);
        p.SetParameter("Intensity", 2);
        Level(.25);
        score.SetParameter(intensity, 0);
        Level(.5);
        score.ResetParameter(intensity);
        Level(.25);
        p.SetState("Scene","Rush");
        Check(p.CaptureDiagnostics().Music.Single().TransitionFrame == 2205, "Missing transition diagnostics.");
        Sample(2201);
        Level(1);
        audio.Update();
        Check(log.Any(n => n.Kind == AudioNotificationKind.Exit && n.Frame == 2205) &&
            log.Any(n => n.Kind == AudioNotificationKind.TransitionCompleted && n.Frame == 2205) &&
            log.Any(n => n.Kind == AudioNotificationKind.Marker && n.Marker == AudioEventPlayer.EventId("Early")),
            "Lost sample-accurate authored transition or marker.");
        Check(p.Trigger("Win"), "Named stinger not triggered.");
        Level(1.5);
        score.Stop();
        using var fx = p.Post("Ambience");
        Level(.5);
        p.SoloBus("Music");
        Level(0);
        p.SoloBus(null);
        using var duck = p.Post("Voice");
        audio.Update(TimeSpan.FromMilliseconds(50));
        Level(.25);
        audio.Update(TimeSpan.FromMilliseconds(50));
        Level(.125);
        duck.Stop();
        audio.Update(TimeSpan.FromMilliseconds(50));
        Level(.25);
        audio.Update(TimeSpan.FromMilliseconds(50));
        Level(.5);
        p.SetBusHighPass("FX", 100);
        Sample(512);
        Level(0);
        var pos = fx.Position;
        fx.Pause();
        Sample(100);
        Check(pos > TimeSpan.Zero && pos == fx.Position, "Playback position advanced through pause.");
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
        Check(SpinWait.SpinUntil(() => player.ScoresBuffered, 5000), "Score did not prime.");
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

    internal static void PreparedSwitchAtExit()
    {
        var bank = Compile("""
        {"loading":{"Lead":"onDemand","Next":"onDemand"},
         "events":{"Play":{"play":{"type":"musicSwitch","group":"Scene","state":true,
          "default":"A","sync":"exit","cases":{
            "A":{"type":"musicSegment","durationMs":100,"tracks":[{"media":"Lead"}]},
            "B":{"type":"musicSegment","durationMs":100,"tracks":[{"media":"Lead"}]},
            "C":{"type":"musicSegment","durationMs":1000,"entryMs":500,
                 "tracks":[{"media":"Next"},{"media":"Next","startMs":500}]}
          }}}}}
        """);
        var next = AudioTests.Wave(44100);
        for (int i = 22050; i < 44100; i++)
            System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(next.AsSpan(44 + 2 * i), (short)(i - 22050));
        var files = new TestCatalog("score", [
            new("Lead", "audio", "wind.binary", 1, AudioTests.Wave(4410)),
            new("Next", "audio", "wind.binary", 1, next), bank
        ], compress: false);
        using var resources = new ResourceManager();
        resources.Register(new WindEngine.Resources.Loaders.BinaryResourceLoader());
        resources.Register(new AudioBankLoader());
        var storage = new WindEngine.Assets.Storage.LooseAssetStorage(files.OpenRead) { WorkerSafe = false };
        resources.Mount(new WindEngine.Assets.AssetPackage("score", "score.catalog", storage));
        var device = new TestAudioDevice();
        using var audio = new AudioService(device);
        using var player = audio.LoadBank(resources.Get<AudioBank>(new("score", "Bank")));
        using var loop = new WindEngine.App.AppLoop();
        using var ambient = loop.Enter();
        var preparation = Task.WhenAll(player.PrepareMediaAsync("Lead"), player.PrepareMediaAsync("Next"));
        var timeout = System.Diagnostics.Stopwatch.StartNew();
        while (!preparation.IsCompleted && timeout.Elapsed < TimeSpan.FromSeconds(5)) { loop.Pump(); Thread.Yield(); }
        Check(preparation.IsCompleted, "Music preparation stalled.");
        preparation.GetAwaiter().GetResult();
        using var playback = player.Post("Play");
        float[] Mix(int count)
        {
            var output = new float[count * 2];
            foreach (var source in device.Sources) if (source.IsActive) source.MixInto(output, count);
            return output;
        }
        // Retarget the pending switch one sample before exit, with no owner
        // update available. The two incoming layers start on different pages.
        Check(Mix(1)[0] == .5f, "Missing prepared lead.");
        player.SetState("Scene", "B");
        Mix(4408);
        player.SetState("Scene", "C");
        var pcm = Mix(4097);
        Check(pcm[0] == .5f && player.StreamUnderruns == 0, "Late switch starved at the entry cue.");
        for (int i = 0; i < 4096; i++)
            Check(pcm[2 * (i + 1)] * 32768 == 16384 + i, "A prepared layer lost alignment across an entry page.");
        Check(player.CaptureDiagnostics().CachedPcmBytes <= 4 * ScoreDecoder.PageFrames * 4, "Excessive score preparation.");
    }

    internal static void WorkerScore()
    {
        var bank = Compile("""
        {"events":{"Play":{"play":{"type":"musicSegment","durationMs":3000,"tracks":[{"media":"Stem"}]}}},
         "loading":{"Stem":"onDemand"}}
        """);
        byte[] ogg = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "audio", "ogg-endian.ogg"));
        var files = new TestCatalog("score", [new("Stem", "audio", "wind.binary", 1, ogg), bank], compress: false);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        int owner = Environment.CurrentManagedThreadId;
        bool gate = false;
        Stream Open(string name)
        {
            if (gate)
            {
                Check(owner != Environment.CurrentManagedThreadId, "Storage blocked the application thread.");
                entered.Set();
                Check(release.Wait(5000), "Audio update or teardown waited on storage.");
            }
            return files.OpenRead(name);
        }
        using var resources = new ResourceManager();
        resources.Register(new WindEngine.Resources.Loaders.BinaryResourceLoader());
        var loader = new AudioBankLoader();
        resources.Register(loader);
        var storage = new WindEngine.Assets.Storage.LooseAssetStorage(Open) { WorkerSafe = true };
        resources.Mount(new WindEngine.Assets.AssetPackage("score", "score.catalog", storage));
        var device = new TestAudioDevice();
        using var audio = new AudioService(device);
        var reference = resources.Get<AudioBank>(new("score", "Bank"));
        using var player = audio.LoadBank(reference);
        gate = true;
        using var playback = player.Post("Play");
        Check(entered.Wait(5000), "Missing worker stream.");
        audio.Update();
        float[] pcm = new float[2048];
        foreach (var source in device.Sources) source.MixInto(pcm, 1024);
        Check(playback.Position == TimeSpan.Zero && playback.IsActive, "A cold bank advanced the music clock.");
        player.StopAll();
        player.Dispose();
        Check(reference.CaptureResidency().LeaseCount == 0 && loader.CachedPcmBytes == 0, "A slow score pinned the bank.");
        release.Set();
        resources.Unmount("score");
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
        float distance = 1;
        left.Follow(() => new(default, -Vector3.UnitZ, Vector3.UnitY), () => new(-Vector3.UnitZ * distance),
            d => 1 - d / 4);
        audio.Update();
        Level(.1875f);
        distance = 4;
        audio.Update();
        Level(0);
        left.ClearSpatial();
        left.ResetParameter("Speed");
        using var transient = player.CreateObject(501);
        bool remove = false;
        transient.Follow(() =>
        {
            if (remove) transient.Dispose();
            return new(default, -Vector3.UnitZ, Vector3.UnitY);
        }, () => new(Vector3.UnitX));
        remove = true;
        audio.Update();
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
