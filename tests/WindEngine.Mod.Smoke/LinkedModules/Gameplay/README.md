# Linked-module quest rewards

This replay builds the existing tuple reward callback as `TupleRewards.netmodule` and links it into `RewardGuest.dll` for .NET 10 and .NET 11. The existing [MemoryRewardGame](../../MemoryViews/Gameplay/Program.cs) executes both packages with the original packed reward tables. The game verifies 19 frames, including the score, hook state and score-bar pixels on each frame.

~~~powershell
$verify = './tests/WindEngine.Mod.Smoke/LinkedModules/Gameplay/verify.ps1'
& $verify
~~~

The default run builds a managed game and writes the staged packages, logs and SHA-256 receipt under `artifacts/mod-linked-modules/gameplay`. The receipt also records the SHA-1 used to check the manifest's linked module row. Reuse one staged package directory when comparing player runs across platforms. SDK-generated debug records contain the staging build path, so a fresh output directory can produce different image hashes.

To replay the same packages using an existing Windows x64 NativeAOT build of `MemoryRewardGame`, pass its EXE to `-Player` and point `-FixturesDirectory` to the previously staged packages.

~~~powershell
$staged = 'artifacts/mod-linked-modules/gameplay/mods'
& $verify -Player $player -FixturesDirectory $staged -OutputDirectory 'artifacts/mod-linked-modules/gameplay-native'
~~~

Use `-AdditionalCases` to replay any staged contract lists in the same game. The four x64 tuple lists have 210 cases in total.

~~~powershell
$tuples = 'artifacts/mod-tuple-layouts'
$cases = @(
    "$tuples/player-x64/cases.tsv"
    "$tuples/semantics/final-frozen/player/cases.tsv"
    "$tuples/extensions/player/cases.tsv"
    "$tuples/callbacks/boxed-final/player/cases.tsv"
)
& $verify -AdditionalCases $cases
~~~

A case list uses tab-separated columns for the case name, guest DLL, adapter DLL, execution mode (`default` or `gc`), and expected stdout. For each additional package file, append a column in the form `package/path=fixture/path`. Fixture paths resolve relative to the case list and may be absolute.
