using System.Globalization;
using System.Numerics;
using Hello.Mod;
using WindEngine;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;
using WindEngine.Mod.JavaScript;
using WindEngine.Mod.Lua;

namespace Hello.Mod.Game
{
    internal static class CoinGameScenario
    {
        internal static void Run(ModPackage luaBonus, ModPackage luaReplacement, ModPackage roundJs, ModPackage ungrantedJs,
            ModPackage csharpAwards, Action<string> report, Action<string, int[], int, int>? present = null,
            ModPackage? csharpReplacement = null, DotNetModBackend? csharpBackend = null,
            (int Initial, int Replacement)? csharpBonuses = null, bool verifyWideScore = false,
            ModPackage? javascriptReplacement = null,
            params (string Stage, int ExpectedAward, Action<ModSession> Attempt)[] rejectedReloads)
        {
            var host = new HeadlessHost();
            var driver = TestGraphics.Create(host);
            var rules = new ScoreRules(bonus: 3);
            using var game = new CoinGame(new AppHostServices(driver, host, host, _ => { }, null), rules);
            game.Initialize();

            var gameplay = typeof(ScoreRules).Assembly;
            var bindings = ModBindings.FromAssemblies(gameplay);
            var lua = new LuaModBackend();
            var javascript = new JavaScriptModBackend();
            var dotnet = csharpBackend ?? new DotNetModBackend();
            using var luaMod = new ModSession(gameplay) { GameApi = bindings.Allow("bonus") };
            using var jsMod = new ModSession(gameplay) { GameApi = bindings.Allow("round") };
            using var csharpMod = new ModSession(gameplay) { GameApi = bindings.Allow("bonus") };

            var space = new InputKeyboardState([KeyCode.Space]);
            int expectedTotal = 0;
            int expectedOriginalCalls = 0;
            BigInteger expectedWideScore = default;
            byte[] savedWideScore = [];
            game.Tick(TimeSpan.Zero);
            VerifyFrame("Idle", 0);
            Collect("Base game", 11);
            Collect("+ Lua", 14, () => luaMod.Reload(lua, luaBonus));
            Collect("+ JavaScript", 28, () => jsMod.Reload(javascript, roundJs));
            int csharpBonus = csharpBonuses?.Initial ?? 6;
            Collect("+ C# DLL", 28 + csharpBonus, () => csharpMod.Reload(dotnet, csharpAwards), verifyWideScore);
            foreach (var step in rejectedReloads)
            {
                Collect(step.Stage, step.ExpectedAward, () => step.Attempt(csharpMod), verifyWideScore);
            }
            if (csharpReplacement is not null)
            {
                if (csharpBonuses is { } bonuses)
                {
                    csharpBonus = bonuses.Replacement;
                    Collect("Reload C# DLL", 28 + csharpBonus, () =>
                    {
                        csharpMod.Reload(dotnet, csharpReplacement);
                        if (verifyWideScore)
                        {
                            string checkpoint = Convert.ToHexString(savedWideScore);
                            if (ScoreRules.Label("") != "00" || ScoreRules.Label(checkpoint) != checkpoint)
                            {
                                throw new InvalidOperationException("The replacement did not restore the binary score checkpoint.");
                            }
                        }
                    }, verifyWideScore);
                }
                else
                {
                    game.Loop.Post(() => csharpMod.Reload(dotnet, csharpReplacement));
                    game.Tick(TimeSpan.Zero);
                    VerifyFrame("Reload C# DLL", 28 + csharpBonus, emit: false);
                }
            }

            int multiplier = 2;
            int remainingBonus = csharpBonus;
            if (javascriptReplacement is not null)
            {
                multiplier = 3;
                Collect("Reload JavaScript", 14 * multiplier + csharpBonus,
                    () => jsMod.Reload(javascript, javascriptReplacement), verifyWideScore);
                // The replacement DLL rewards its first three pickups: DLL reload, JS reload, then Lua reload.
                remainingBonus = 0;
            }
            Collect("Reload Lua", 15 * multiplier + csharpBonus, () => luaMod.Reload(lua, luaReplacement), verifyWideScore);
            Collect("Unload JavaScript", 15 + remainingBonus, jsMod.Dispose, verifyWideScore);
            Collect("Unload C# DLL", 15, csharpMod.Dispose);
            Collect("Unload Lua", 11, luaMod.Dispose);

            // The hook runs within the update. The denial must preserve the score and skip the original rule.
            using (var ungranted = new ModSession(gameplay) { GameApi = bindings.Allow("round") })
            {
                game.Loop.Post(() => ungranted.Reload(javascript, ungrantedJs));
                host.Keyboard = space;
                try
                {
                    game.Tick(game.Frames.Step);
                    throw new InvalidOperationException("The bonus API should have been denied.");
                }
                catch (InvalidOperationException error) when (error.GetBaseException() is UnauthorizedAccessException denied &&
                                                              denied.Message.Contains("Game API 'bonus'", StringComparison.Ordinal))
                {
                    VerifyFrame("Deny ungranted API", 11);
                }
            }

            host.Keyboard = InputKeyboardState.Empty;
            game.Tick(TimeSpan.Zero);
            Collect("Resume base game", 11);
            report("PASS WindEngine player Mod game loop");

            void Collect(string stage, int expectedAward, Action? changeMods = null, bool recordWideScore = false)
            {
                if (changeMods is not null)
                {
                    game.Loop.Post(changeMods);
                }

                host.Keyboard = space;
                game.Tick(game.Frames.Step);
                expectedTotal += expectedAward;
                expectedOriginalCalls++;
                VerifyFrame(stage, expectedAward);
                if (recordWideScore)
                {
                    string encoded = ScoreRules.Label("") ?? throw new InvalidOperationException("Missing score checkpoint.");
                    savedWideScore = Convert.FromHexString(encoded);
                    var wideScore = new BigInteger(savedWideScore, isUnsigned: true, isBigEndian: true);
                    expectedWideScore = expectedWideScore * 2 + ((BigInteger.One << 136) + 1) * expectedAward;
                    if (wideScore != expectedWideScore || wideScore <= UInt128.MaxValue ||
                        !savedWideScore.AsSpan().SequenceEqual(expectedWideScore.ToByteArray(isUnsigned: true, isBigEndian: true)))
                    {
                        throw new InvalidOperationException($"{stage} produced an unexpected binary score checkpoint.");
                    }

                    report($"Wide score {stage} total={wideScore.ToString(CultureInfo.InvariantCulture)} save={encoded}");
                }

                game.Tick(game.Frames.Step);
                VerifyFrame(stage + " (held)", expectedAward, emit: false);
                host.Keyboard = InputKeyboardState.Empty;
                game.Tick(game.Frames.Step);
            }

            void VerifyFrame(string stage, int expectedAward, bool emit = true)
            {
                if (game.LastAward != expectedAward || game.TotalScore != expectedTotal || rules.OriginalCalls != expectedOriginalCalls)
                {
                    throw new InvalidOperationException($"{stage}: expected {expectedAward}/{expectedTotal}/{expectedOriginalCalls} award/total/original calls, " +
                        $"got {game.LastAward}/{game.TotalScore}/{rules.OriginalCalls}.");
                }

                int start = CoinGame.BarY * driver.BackBufferWidth + CoinGame.BarX;
                var frame = driver.ReadFrame();
                ReadOnlySpan<int> bar = frame.Slice(start, CoinGame.BarWidth);
                for (int x = 0; x < bar.Length; x++)
                {
                    var expectedColor = x < expectedAward ? CoinGame.Ink : CoinGame.Background;
                    if ((uint)bar[x] != expectedColor.ToInt())
                    {
                        throw new InvalidOperationException($"{stage}: pixel {x} does not match the {expectedAward}px award bar.");
                    }
                }

                if (emit)
                {
                    report($"{stage,-22} award={expectedAward,2} total={game.TotalScore,3} bar={expectedAward,2}px");
                    present?.Invoke(stage, frame.ToArray(), driver.BackBufferWidth, driver.BackBufferHeight);
                }
            }
        }
    }
}
