[CmdletBinding()]
param(
    [string] $Player,
    [string] $OutputDirectory,
    [string] $ModPackageVersion,
    [switch] $RequireOrdinalCasing
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../..'))
if (!$Player) {
    $published = Join-Path $repository 'artifacts/mod-game-tasks/native-x64'
    $Player = Join-Path $published 'player/GameFrames.exe'
    if (!$ModPackageVersion) {
        $ModPackageVersion = (Get-Content -Raw -LiteralPath (Join-Path $published 'result.json') | ConvertFrom-Json).package
    }
}
if (!$OutputDirectory) {
    $OutputDirectory = Join-Path $repository 'artifacts/mod-target-frameworks/gameplay'
}

$playerPath = (Resolve-Path -LiteralPath $Player).Path
$output = [IO.Path]::GetFullPath($OutputDirectory)
$build = Join-Path $output 'sdk'
$replay = Join-Path $output 'replay'
$oracle = Join-Path $PSScriptRoot 'Oracle/FrameworkOracle.csproj'
$bclProbe = Join-Path $PSScriptRoot 'NewBcl/NewBcl.csproj'
$bclReplay = Join-Path $output 'bcl-replay'

& dotnet build $oracle -c Release --artifacts-path $build --nologo "-p:ModPackageVersion=$ModPackageVersion"
if ($LASTEXITCODE -ne 0) { throw 'Framework oracle build failed.' }

$fixtures = foreach ($framework in 'net10.0', 'net11.0') {
    $assembly = Join-Path $build "bin/FrameworkOracle/release_$framework/FrameworkOracle.dll"
    $fixture = & dotnet $assembly $replay $framework
    if ($LASTEXITCODE -ne 0) { throw "CoreCLR oracle failed for $framework." }
    $fixture | ConvertFrom-Json -AsHashtable
}

$fixtures | ConvertTo-Json -AsArray -Depth 6 | Set-Content -Encoding utf8 (Join-Path $replay 'clr.json')
& $playerPath --replay $replay | Tee-Object -FilePath (Join-Path $output 'player.log')
if ($LASTEXITCODE -ne 0) { throw 'NativeAOT replay failed.' }

& dotnet build $bclProbe -c Release --artifacts-path $build --nologo "-p:ModPackageVersion=$ModPackageVersion"
if ($LASTEXITCODE -ne 0) { throw 'The .NET 11 BCL probe build failed.' }

& dotnet (Join-Path $build 'bin/NewBcl/release/NewBcl.dll') $bclReplay |
    Tee-Object -FilePath (Join-Path $output 'bcl-clr.log')
if ($LASTEXITCODE -ne 0) { throw 'The .NET 11 BCL oracle failed.' }

$bclOutput = & $playerPath --replay $bclReplay 2>&1
$bclExitCode = $LASTEXITCODE
$bclOutput | ForEach-Object { "$_" } | Set-Content -Encoding utf8 (Join-Path $output 'bcl-player.log')
$expectedFault = "Unsupported mod call 'System.Char System.Char::ToUpperOrdinal(System.Char)'"
$caseCount = ((Get-Content -Raw -LiteralPath (Join-Path $bclReplay 'clr.json') | ConvertFrom-Json -AsHashtable)[1].Results).Count
if ($bclExitCode -eq 0 -and $bclOutput -match "^PASS net11-ordinal-casing: $caseCount cases matched the CLR\.$") {
    Write-Output "Ordinal casing matched the .NET 11 CLR in $caseCount batches and cases."
} elseif (!$RequireOrdinalCasing -and $bclExitCode -ne 0 -and $bclOutput -match [regex]::Escape($expectedFault)) {
    Write-Output 'Ordinal casing is unavailable in this player.'
} else {
    throw "Ordinal casing replay failed. Exit code $bclExitCode. See $output/bcl-player.log."
}
exit 0
