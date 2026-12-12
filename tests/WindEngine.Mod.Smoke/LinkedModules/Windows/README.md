# Windows NativeAOT linked-module acceptance

The opt-in `Hello.Mod.Game` player runs the linked coin packages in both hot-swap orders with Lua and JavaScript on the same hook. The coin replay also verifies a binary `BigInteger` checkpoint across DLL reload and records four balances per replay. The same executable runs the linked reward game and the staged CLR contract comparisons. The games verify their Direct3D 11 offscreen framebuffers.

Run the commands from the repository root in PowerShell 7.4 or newer. Staging uses the .NET 11 SDK, the .NET Framework 4.8 targeting pack and ILAsm, and x64 and x86 desktop runtimes for .NET 10.0.15 and .NET 11.0.0.

## Record the local SDK archives

Set `$version` to the version of the five local packages. The [sample's package instructions](../../../../samples/Hello/examples/Hello.Mod.Game/README.md) show how to build them.

~~~powershell
$ErrorActionPreference = 'Stop'
$tests = './tests/WindEngine.Mod.Smoke'
$linked = "$tests/LinkedModules"
$work = (New-Item -ItemType Directory -Force 'artifacts/linked-module-acceptance').FullName
$feed = (Resolve-Path 'artifacts/packages').Path
$version = '0.1.0-mod.modules.g07416fee94d545c3a46649a8b237144c.1'
$packages = foreach ($id in 'WindEngine.Mod', 'WindEngine.Mod.Build', 'WindEngine.Mod.DotNet',
    'WindEngine.Mod.JavaScript', 'WindEngine.Mod.Lua') {
    $file = "$id.$version.nupkg"
    @{ id = $id; file = $file; sha256 = (Get-FileHash -LiteralPath (Join-Path $feed $file)).Hash }
}
$sdk = "$work/package.json"
@{ version = $version; packages = $packages } | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath $sdk
~~~

## Stage cases and game packages

The layout cases use architecture-specific CLR output. The other three tuple lists are shared. Together the four lists contain 210 cases for each player. The linked-module fixtures add ten cases for manifest and linked types, resources, the file entry point, and linked globals.

~~~powershell
dotnet build "$tests/CoreClrOracle/WindRunner.csproj" -c Release --artifacts-path "$work/runner" "-p:ModPackageVersion=$version" "-p:RestoreAdditionalProjectSources=$feed"
if ($LASTEXITCODE) { throw 'WindRunner build failed.' }
$runner = "$work/runner/bin/WindRunner/release/WindRunner.dll"

dotnet build "$tests/MemoryViews/TupleLayouts/TupleLayouts.csproj" -c Release --artifacts-path "$work/layout-sdk"
if ($LASTEXITCODE) { throw 'TupleLayouts build failed.' }
$layouts = foreach ($framework in 'net10.0', 'net11.0') {
    $guest = "$work/layout-sdk/bin/TupleLayouts/release_$framework/TupleLayouts.dll"
    $selectors = @(dotnet $runner --selectors $guest TupleLayouts)
    if ($LASTEXITCODE -or $selectors.Count -ne 8) { throw "Unexpected layout selectors for $framework." }
    @{ Name = "TupleLayouts-$framework"; Guest = $guest; Type = 'TupleLayouts'; Framework = $framework; Selectors = $selectors }
}
foreach ($arch in 'x64', 'x86') {
    & "$tests/MemoryViews/stage-player.ps1" -Runner $runner -Suites $layouts -DesktopArchitecture $arch -OutputDirectory "$work/layout-$arch"
}
foreach ($suite in 'ValueTupleContracts', 'TupleExtensionContracts', 'ValueTupleCallbacks') {
    & "$tests/$suite/verify.ps1" -Runner $runner -StagePlayer -OutputDirectory "$work/$suite"
}

& "$linked/verify.ps1" -OutputDirectory "$work/framework"
& "$linked/stage-player.ps1" -Runner $runner -ReferenceDirectory "$work/framework" -OutputDirectory "$work/linked-cases"
& "$linked/CoinGame/stage.ps1" -OutputDirectory "$work/coins"
& "$linked/Gameplay/verify.ps1" -OutputDirectory "$work/rewards"
~~~

## Run acceptance

Pass four tuple lists with `-TupleCases`, using the layout list for the player's architecture. `-AdditionalCases` supplies other contract lists, including the [architecture-specific CLR comparisons](../../Web/LinkedGameplay/README.md#additional-desktop-clr-comparisons). The receipt records the actual number of tuple cases, every input list hash, and the guest, adapter, package files and desktop stdout hashes for additional cases.

~~~powershell
$oracle = "$linked/Windows/verify.ps1"
$shared = @(
    "$work/ValueTupleContracts/player/cases.tsv"
    "$work/TupleExtensionContracts/player/cases.tsv"
    "$work/ValueTupleCallbacks/player/cases.tsv"
)
$tupleX64 = @("$work/layout-x64/cases.tsv") + $shared
$tupleX86 = @("$work/layout-x86/cases.tsv") + $shared
$inputs = @{
    SdkManifest = $sdk
    PackageSource = $feed
    AdditionalCases = @("$work/linked-cases/cases.tsv")
    CoinMods = "$work/coins/mods"
    RewardMods = "$work/rewards/mods"
}
& $oracle @inputs -Managed -TupleCases $tupleX64 -OutputDirectory "$work/windows/managed"
& $oracle @inputs -RuntimeIdentifier win-x64 -TupleCases $tupleX64 -OutputDirectory "$work/windows/win-x64"
& $oracle @inputs -RuntimeIdentifier win-x86 -TupleCases $tupleX86 -OutputDirectory "$work/windows/win-x86"
~~~

The script verifies the SDK archive hashes and the four runtime assembly versions. For fresh builds it also hashes the packages selected by NuGet for the game and the woven gameplay assembly. The native receipt records the PE machine, CLI header, dynamic-code status and game package hashes. To replay a previously published EXE with the same SDK, add `-ExistingPlayer $player` and use its executable hash to match the original build receipt.

For an ordinary managed publish, pass `-Managed -ExistingPlayer <publish-directory>/Hello.Mod.Game.dll`. The verifier compares the four runtime DLLs in that directory with the bytes in the SDK archives. It records the assembly hashes in `managedAssemblies`.

To exercise failed hot swaps, stage the coin packages with `CoinGame/stage.ps1 -CheckRejectedReloads` and pass `-CheckRejectedReloads` to this verifier. It runs the normal and recovery games in both directions with the same player and records the rejected entry DLL hashes in `fixtures`. Each transcript is compared with the expected award, cumulative score, pixel bar and serialized balance at each stage.

The local `0.1.0-mod.compat.20261204.7` SDK has a published Windows x64 managed player, a .NET 11 F# score module and a .NET 10 C# score module. From the repository root, replay them without building a player or recompiling a mod.

~~~powershell
$release = (Resolve-Path 'artifacts/mod-sdk-20261204-7').Path
& ./tests/WindEngine.Mod.Smoke/LinkedModules/Windows/verify.ps1 -Managed `
    -ExistingPlayer "$release/published-game/Hello.Mod.Game.dll" -SdkManifest "$release/package.json" `
    -PackageSource "$release/packages" -CoinMods "$release/coins/mods" -CheckRejectedReloads `
    -RewardMods "$release/rewards" -TupleCases "$release/layout-x64/cases.tsv" `
    -AdditionalCases @("$release/activation/cases.tsv", "$release/module-reflection/cases.tsv", "$release/fsharp-contracts/cases.tsv") `
    -WideLayoutFixture "$release/wide-layout" -OutputDirectory "$release/replay-managed"
~~~

To replay the .NET 10 F# rules with the same player and references, set `-CoinMods "$release/coins-fs10/mods"`. The preceding `.6` release has the same directory layout for the C# and VB replay. Its additional cases are in `activation` and `module-reflection`.

Use `-CheckJavaScriptReload` to replace all three mods in one game. This includes the three rejected DLL attempts. Build the linked replay player from the current sample and reuse the same SDK and queued coin fixtures. Its published `mods/round-v2.js` changes the final-round multiplier from two to three. After a successful DLL swap the next pickup runs the new JavaScript, the following pickup runs the new Lua, and the DLL updates its saved balance on both. Each direction verifies 16 frames, eight checkpoints and a final score of 377. The receipt includes the script hash for staging the same inputs on another host.

For a queue of three rewards per active DLL, pass `-UseAwardQueue` to the coin staging command. The [browser replay instructions](../../Web/LinkedGameplay/README.md#additional-desktop-clr-comparisons) list the four portable case files for linked lists, reflected construction, generic math and the game-supplied framework library. Append the same files to `$inputs.AdditionalCases` for both Windows architectures.

Add the [wide numeric guest](../../WideNumericContracts/README.md)'s `player/x64/cases.tsv` or `player/x86/cases.tsv` to the corresponding Windows run. Pass `-WideLayoutFixture` with the path to the browser bundle staged with `-IncludeWideLayout`. Each player then runs the compiled layout probe and compares its output with the same probe interpreted from the bundle DLL. The `wideLayout` receipt records both input hashes and the layout observed on that player.
