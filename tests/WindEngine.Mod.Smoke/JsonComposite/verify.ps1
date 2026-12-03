#Requires -Version 7.4
param(
    [string]$OutputDirectory = "$PSScriptRoot/../../../artifacts/mod-json-composite",
    [string]$Runner
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../AssemblyTypes/PlayerReplay/common.ps1"
$dotnet = (Get-Command dotnet).Source
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$stage = [IO.Directory]::CreateDirectory((Join-Path $output 'player')).FullName

& $dotnet build "$PSScriptRoot/JsonComposite.csproj" -c Release --artifacts-path "$output/sdk" -v:q
if ($LASTEXITCODE) { throw 'JSON guest build failed.' }
if (!$Runner) {
    & $dotnet build "$PSScriptRoot/../CoreClrOracle/WindRunner.csproj" -c Release --artifacts-path "$output/sdk" -v:q
    if ($LASTEXITCODE) { throw 'Wind runner build failed.' }
    $Runner = "$output/sdk/bin/WindRunner/release/WindRunner.dll"
}
$Runner = (Resolve-Path -LiteralPath $Runner).Path

$source = "$output/sdk/bin/JsonComposite/release"
foreach ($file in 'JsonComposite.dll','JsonComposite.runtimeconfig.json') {
    Copy-Item -LiteralPath "$source/$file" -Destination $stage
}
$guest = Join-Path $stage 'JsonComposite.dll'
$cases = foreach ($selector in 'Shapes','InterfaceAndStruct','Annotations','Errors','Depth') {
    $log = Join-Path $stage $selector
    $reference = Invoke-ReplayProcess $dotnet @($guest, $selector) $stage "$log.clr"
    $wind = Invoke-ReplayProcess $dotnet @($Runner, $guest, 'JsonCompositeProbe', $selector, 'default') $stage "$log.wind"
    $expected = [IO.File]::ReadAllText("$log.clr.stdout.log").ReplaceLineEndings("`n")
    $observed = [IO.File]::ReadAllText("$log.wind.stdout.log").ReplaceLineEndings("`n")
    if ($reference.exit -ne 0 -or $wind.exit -ne 0 -or $reference.errorText -or $wind.errorText -or $expected -cne $observed) {
        throw "JSON case '$selector' differs from desktop CLR. See $log.*.log."
    }

    $adapter = "$log.adapter.dll"
    $emission = Invoke-ReplayProcess $dotnet @($Runner, '--emit-adapter', $guest, 'JsonCompositeProbe', $selector, $adapter) $stage "$log.adapter"
    if ($emission.exit -ne 0 -or $emission.errorText -or !(Test-Path -LiteralPath $adapter)) {
        throw "JSON adapter emission failed for '$selector'. See $log.adapter.stderr.log."
    }
    Write-Host "PASS $selector"
    "JsonComposite/$selector`tJsonComposite.dll`t$selector.adapter.dll`tdefault`t$selector.clr.stdout.log"
}
$manifest = Join-Path $stage 'cases.tsv'
$cases | Set-Content -LiteralPath $manifest
Write-Output "PASS $($cases.Count) JSON cases matched desktop CLR. Player manifest at $manifest."
