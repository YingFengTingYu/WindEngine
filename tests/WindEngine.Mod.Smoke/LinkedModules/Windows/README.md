# Windows NativeAOT linked-module acceptance

The opt-in `Hello.Mod.Game` player runs the linked coin packages in both hot-swap orders with Lua and JavaScript on the same hook. The same executable runs the linked reward game and the staged CLR contract comparisons. The games verify their actual software framebuffers.

Run the commands from the repository root in PowerShell 7.4 or newer. Staging uses the .NET 11 SDK, the .NET Framework 4.8 targeting pack and ILAsm, and x64 and x86 desktop runtimes for .NET 10.0.15 and .NET 11.0.0.

## Record the local SDK archives

Set `$version` to the version of the five local packages. The [sample's package instructions](../../../../samples/Hello.Mod.Game/README.md) show how to build them.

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

The layout cases use architecture-specific CLR output. The other three tuple lists are shared. Together the four lists contain 210 cases for each player. The linked list adds ten cases for manifest and linked types, resources, the file entry point, and linked globals.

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

Pass four tuple lists with `-TupleCases`, using the layout list for the player's architecture. `-AdditionalCases` supplies other contract lists. The receipt records the actual number of tuple cases and every input manifest hash, so the same options also support a smaller replay.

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

The script verifies the SDK archive hashes and the four runtime assembly versions. The native receipt records the PE machine, CLI header, dynamic-code status and game package hashes. To replay a previously published EXE with the same SDK, add `-ExistingPlayer $player` to its invocation.
