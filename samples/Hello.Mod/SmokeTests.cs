using WindEngine.Mod;
using WindEngine.Mod.DotNet;
using WindEngine.Mod.JavaScript;
using WindEngine.Mod.Lua;

namespace Hello.Mod
{
    internal static class SmokeTests
    {
        public static void Run(ModFiles files, string referencePath)
        {
            var rules = new ScoreRules(3);
            var gameplay = typeof(ScoreRules).Assembly;
            var handles = new ModHandles();
            var token = handles.Create(rules);
            var lua = new LuaModBackend();
            var js = new JavaScriptModBackend();
            var dotnet = new DotNetModBackend();
            int notifications = 0;

            using var mod = new ModSession(gameplay)
            {
                GameApi = (target, name, args) => (target, name) switch
                {
                    (ScoreRules receiver, "base") => receiver.Award(Convert.ToInt32(args[0])),
                    (_, "token") => token,
                    (_, "read") when args is [string id] && handles.TryGet<ScoreRules>(id, out var receiver) => receiver.Bonus,
                    (null, "notify") when args is ["ready"] => ++notifications,
                    _ => throw new ArgumentException($"Unknown game API '{name}'.")
                }
            };
            Equal(5, rules.Award(4));
            Fails("ArgumentOutOfRangeException", () => rules.Award(-1));
            Equal(2, rules.OriginalCalls);
            mod.Reload(lua, ModPackage.FromText("isolated.lua", """
            secret = 7
            hook("score.award.v1", function(x)
                if x == -1 then error("bad score") end
                if x == -2 then while true do end end
                return game("base", x) + game("read", game("token"))
            end)
            """));
            for (int i = 0; i < 3; i++)
            {
                Fails("bad score", () => rules.Award(-1));
            }

            Fails("execution budget", () => rules.Award(-2));
            Equal(8, rules.Award(4));
            Equal(3, rules.OriginalCalls);

            using (var neighbor = new ModSession(gameplay))
            {
                neighbor.Reload(lua, ModPackage.FromText("neighbor.lua", """
                hook("score.enabled", function() return secret == nil end)
                """));
                Equal(true, ScoreRules.Enabled(false));
            }
            Fails("Unexpected end of input", () => mod.Reload(js, ModPackage.FromText("bad.js", "hook(")));
            Fails("Unknown mod hook 'unknown'", () => mod.Reload(lua, ModPackage.FromText("unknown.lua", """
            hook("score.award.v1", function() return 99 end)
            hook("unknown", function() end)
            """)));
            Fails("StatementsCountOverflowException", () => mod.Reload(js, ModPackage.FromText("loop.js", "while (true) {}")));
            Equal(8, rules.Award(4));
            Equal(true, handles.Release(token));
            Fails("Unknown game API 'read'", () => rules.Award(4));

            mod.Reload(js, ModPackage.FromText("types.js", """
            hook("score.label", s => s === null ? null : s + "!");
            hook("score.scale", (n, factor, add) => n * factor + add);
            hook("score.notify", () => { proceed(); game("notify", "ready"); });
            hook("score.enabled", x => !x);
            hook("score.award.v1", () => { proceed(); return proceed(); });
            """));
            Equal<string?>(null, ScoreRules.Label(null));
            Equal("ok!", ScoreRules.Label("ok"));
            Equal(false, ScoreRules.Enabled(true));
            ScoreRules.Notify();
            Equal(1, notifications);
            Equal(1, ScoreRules.OriginalNotifications);
            Equal(uint.MaxValue, ScoreRules.Scale(uint.MaxValue, 1f, 0d));
            Fails("representable as UInt32", () => ScoreRules.Scale(1, .5f, 0d));
            Fails("representable as UInt32", () => ScoreRules.Scale(uint.MaxValue, 1f, 1d));
            var before = rules.OriginalCalls;
            Fails("at most once", () => rules.Award(4));
            Equal(before + 1, rules.OriginalCalls);

            Fails("Duplicate mod hook 'score.enabled'", () => mod.Reload(js, ModPackage.FromText("duplicate.js", """
            hook("score.enabled", () => true);
            hook("score.enabled", () => false);
            """)));
            Equal(false, ScoreRules.Enabled(true));
            Fails("BadImageFormatException", () => mod.Reload(dotnet,
                new ModPackage("broken.dll", new Dictionary<string, byte[]> { ["broken.dll"] = [0] })));
            Equal("still active!", ScoreRules.Label("still active"));
            mod.Dispose();
            Equal(5, rules.Award(4));

            // Check both load-time validation and rejection on the first call, before a value is returned.
            void RejectGuest(ModPackage package, string diagnostic, Func<object?, string, object?[], object?>? api = null)
            {
                using var candidate = new ModSession(gameplay) { GameApi = api };
                Fails(diagnostic, () =>
                {
                    candidate.Reload(dotnet, package);
                    rules.Award(4);
                });
            }
            RejectGuest(files.Assembly("Unsupported"), "System.Environment::get_ProcessorCount");
            var collection = files.Assembly("ExplicitGc");
            RejectGuest(collection, "System.GC::Collect");
            using (var allowed = new ModSession(gameplay))
            {
                allowed.Reload(dotnet.WithExplicitGarbageCollection(), collection);
                Equal(42, rules.Award(0));
            }
            RejectGuest(files.Assembly("CSharpAwards"), "Missing package dependency 'MathNet.Numerics", (_, _, _) => 3);
            var restricted = ModBindings.FromAssemblies(gameplay).Allow("round");
            RejectGuest(files.Assembly("CSharpAwards", "MathNet.Numerics.dll"), "Game API 'bonus' is not granted", restricted);
            Equal(5, rules.Award(4));
            using var semantics = new ModSession(gameplay);
            var vmPackage = files.Assembly("VmSemantics");
            semantics.Reload(dotnet, vmPackage);
            Equal(42, rules.Award(4));
            Equal(1, ScoreRules.Count());
            using var second = new ModSession(gameplay);
            second.Reload(dotnet, vmPackage);
            Equal(21, ScoreRules.Count());
            semantics.Dispose();
            Equal(2, ScoreRules.Count());
            second.Reload(dotnet, vmPackage);
            Equal(1, ScoreRules.Count());
            second.Dispose();
            CheckInFlightReload();
            using (var reference = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(referencePath)))
            {
                using (var differential = new ModSession(gameplay))
                {
                    differential.Reload(dotnet, vmPackage);
                    if (reference.RootElement.GetArrayLength() == 0)
                    {
                        throw new InvalidDataException("No CLR results.");
                    }

                    foreach (var item in reference.RootElement.EnumerateArray())
                    {
                        int actual = rules.Award(item.GetProperty("id").GetInt32());
                        int expected = item.GetProperty("expected").GetInt32();
                        string? name = item.GetProperty("name").GetString();
                        if (actual != expected)
                        {
                            throw new InvalidOperationException($"{name}: CLR {expected}, player {actual}.");
                        }

                        Console.WriteLine($"{name} = {actual} (CLR and player)");
                    }
                }
            }

            var imports = files.Assembly("NativeImports");
            Console.WriteLine($"Registered P/Invoke and internal call = {ImportProbe.Run(imports.ReadBytes(imports.EntryPoint).ToArray())}");
            var profile = files.Assembly("LibraryProfileGuest", "ImmutableRules.dll");
            int libraryScore = LibraryProfileProbe.Run(profile.ReadBytes(profile.EntryPoint).ToArray(),
                profile.ReadBytes("ImmutableRules.dll").ToArray(), File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
                    "game-libraries", "System.Collections.Immutable.dll")));
            if (libraryScore != 52)
            {
                throw new InvalidOperationException($"Unexpected immutable stack result {libraryScore}.");
            }

            Console.WriteLine($"Game-supplied System.Collections.Immutable = {libraryScore}");
            Console.WriteLine("Mod smoke tests passed.");
        }

        private static void CheckInFlightReload()
        {
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            using var mod = new ModSession(typeof(ScoreRules).Assembly)
            {
                GameApi = (_, name, _) =>
                {
                    Equal("wait", name);
                    entered.Set();
                    if (!release.Wait(TimeSpan.FromSeconds(5)))
                    {
                        throw new TimeoutException("Old mod was never released.");
                    }

                    return 11;
                }
            };
            mod.Reload(new LuaModBackend(), ModPackage.FromText("old.lua", """
            hook("score.count", function() return game("wait") + proceed() end)
            """));
            var oldCall = Task.Run(ScoreRules.Count);
            try
            {
                if (!entered.Wait(TimeSpan.FromSeconds(5)))
                {
                    throw new TimeoutException("Old mod never reached the game call.");
                }

                mod.Reload(new JavaScriptModBackend(), ModPackage.FromText("new.js", """hook("score.count", () => 20);"""));
                Equal(20, ScoreRules.Count());
                mod.Dispose();
                Equal(0, ScoreRules.Count());
            }
            finally
            {
                release.Set();
                Equal(11, oldCall.GetAwaiter().GetResult());
            }
        }

        private static void Equal<T>(T expected, T actual)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
            }
        }

        private static void Fails(string diagnostic, Action action)
        {
            try { action(); }
            catch (Exception error)
            {
                for (Exception? cause = error; cause is not null; cause = cause.InnerException)
                {
                    if (cause.GetType().Name == diagnostic || cause.Message.Contains(diagnostic, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                }

                throw new InvalidOperationException($"Expected an error containing '{diagnostic}'.", error);
            }
            throw new InvalidOperationException($"Expected an error containing '{diagnostic}', but the operation succeeded.");
        }
    }
}
