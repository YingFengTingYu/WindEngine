param(
    [Parameter(Mandatory)][string]$SourceRoot,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$ModPackageVersion,
    [string]$NativePlayer
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../AssemblyTypes/PlayerReplay/common.ps1"
$source = (Resolve-Path -LiteralPath $SourceRoot).Path
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$work = [IO.Directory]::CreateDirectory("$out/build-$([guid]::NewGuid().ToString('N'))").FullName
$logs = [IO.Directory]::CreateDirectory("$work/logs").FullName
$dotnet = (Get-Command dotnet).Source
$images = [ordered]@{}
$build = @('-c', 'Release', '-m:1', '--nologo', '-v:q', '--artifacts-path', "$work/sdk")
if ($NativePlayer) { $NativePlayer = (Resolve-Path -LiteralPath $NativePlayer).Path }

# Use only the pinned inputs. Accept a checkout with CRLF and stage the original LF bytes.
foreach ($line in Get-Content "$PSScriptRoot/../CoreClrContracts/sources.sha256") {
    $digest, $name = $line -split ' ', 2
    if ($name -notmatch '^ManagedNet10\.(ApiContracts|Smoke|GcContracts)/') { continue }
    $target = Join-Path $work $name
    [void][IO.Directory]::CreateDirectory((Split-Path $target))
    $contents = [IO.File]::ReadAllText((Join-Path $source $name)).Replace("`r`n", "`n")
    [IO.File]::WriteAllText($target, $contents)
    if ((Get-ReplayDigest $target) -ne $digest) { throw "Unexpected upstream source $name" }
}
[void][IO.Directory]::CreateDirectory("$work/OriginalOracle")
Copy-Item "$PSScriptRoot/OriginalOracle.cs.txt" "$work/OriginalOracle/Program.cs"
'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup></Project>' |
    Set-Content "$work/OriginalOracle/OriginalOracle.csproj"
foreach ($project in 'ManagedNet10.Smoke', 'ManagedNet10.GcContracts', 'ManagedNet10.ApiContracts', 'OriginalOracle') {
    & $dotnet build "$work/$project/$project.csproj" @build
    if ($LASTEXITCODE) { throw "Build failed for $project" }
    $images[$project] = Get-ReplayDigest "$work/sdk/bin/$project/release/$project.dll"
}
if ($ModPackageVersion) { $build += "-p:ModPackageVersion=$ModPackageVersion" }
& $dotnet build "$PSScriptRoot/../CoreClrOracle/WindRunner.csproj" @build
if ($LASTEXITCODE) { throw 'WindRunner build failed' }
$runner = "$work/sdk/bin/WindRunner/release/WindRunner.dll"
$oracle = "$work/sdk/bin/OriginalOracle/release/OriginalOracle.dll"
$images['backend'] = Get-ReplayDigest "$work/sdk/bin/WindRunner/release/WindEngine.Mod.DotNet.dll"
if ($NativePlayer) { $images['player'] = Get-ReplayDigest $NativePlayer }

# These six upstream checks require host-specific inputs or expect a different contract on CoreCLR.
$excluded = @{
    TestVarargsRejected = 'minimal runtime rejection with an invalid argument cookie'
    TestWorkerThreadRejected = 'worker thread rejection'
    TestUnsupportedNativeEntry = 'native library rejection'
    TestCommandLineArguments = 'expects the original executable name'
    TestReflection = 'expects a synthesized StructLayoutAttribute'
    TestStructLayoutAttributeOnly = 'expects a synthesized StructLayoutAttribute'
}
$entries = Get-Content "$PSScriptRoot/../CoreClrOracle/entry-scope-native.tsv" |
    Where-Object { !($_.StartsWith('#')) } | ConvertFrom-Csv -Delimiter "`t"
function Compare-Output($desktop, $guest, $reference, $actual) {
    $desktop.exit -eq 0 -and $guest.exit -eq 0 -and
        (Get-ReplayDigest "$reference.stdout.log") -eq (Get-ReplayDigest "$actual.stdout.log") -and
        (Get-ReplayDigest "$reference.stderr.log") -eq (Get-ReplayDigest "$actual.stderr.log")
}
$rows = foreach ($test in $entries) {
    $name = $test.method
    if ($excluded.ContainsKey($name)) { continue }
    $project = "ManagedNet10.$($test.suite)"
    $guest = "$work/sdk/bin/$project/release/$project.dll"
    $log = "$logs/$project.$name"
    $profile = if ($test.suite -eq 'GcContracts' -or $name -eq 'TestArrayLayout') { 'gc' } else { 'default' }
    $scalar = $name -eq 'TestHardwareFallbackAndUtf8Count'
    $previous = $env:DOTNET_EnableHWIntrinsic
    try {
        if ($scalar) { $env:DOTNET_EnableHWIntrinsic = '0' }
        $desktop = Invoke-ReplayProcess $dotnet @($oracle, $guest, "$project.Program", $name) $work "$log.clr"
    } finally {
        if ($scalar) { $env:DOTNET_EnableHWIntrinsic = $previous }
    }
    $wind = Invoke-ReplayProcess $dotnet @($runner, $guest, "$project.Program", $name, $profile) $work "$log.wind"
    $row = [ordered]@{
        suite = $test.suite
        method = $name
        profile = $profile
        desktopScalar = $scalar
        desktopExit = $desktop.exit
        managedExit = $wind.exit
        matched = Compare-Output $desktop $wind "$log.clr" "$log.wind"
    }
    if ($NativePlayer) {
        $adapter = "$log.Adapter.dll"
        & $dotnet $runner --emit-adapter $guest "$project.Program" $name $adapter
        if ($LASTEXITCODE) { throw "Creating adapter failed for $name" }
        $nativeArgs = @('--probe', $guest, $adapter)
        if ($profile -eq 'gc') { $nativeArgs += 'gc' }
        $native = Invoke-ReplayProcess $NativePlayer $nativeArgs $work "$log.native"
        $row.nativeExit = $native.exit
        $row.nativeMatched = Compare-Output $desktop $native "$log.clr" "$log.native"
    }
    [pscustomobject]$row
}
$report = [ordered]@{
    revision = '9e925700c5c62ba029f28f4382b6c914ee2884d3'
    sdkVersion = $ModPackageVersion
    sha256 = $images
    logs = $logs
    excluded = $excluded
    cases = @($rows)
}
$report | ConvertTo-Json -Depth 5 | Set-Content "$out/original.json"
$failed = @($rows | Where-Object { !$_.matched -or ($NativePlayer -and !$_.nativeMatched) })
if ($rows.Count -ne 92 -or $failed.Count) { throw "Original cases differed: $($failed.method -join ', '). See $out/original.json" }
Write-Output "$($rows.Count) original methods matched. See $out/original.json"
