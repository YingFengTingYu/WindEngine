#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string]$Runner,
    [string]$OutputDirectory,
    [switch]$StagePlayer
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/../../..").Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-channels/value-tasks' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$runnerPath = (Resolve-Path -LiteralPath $Runner).Path
$sdk = Join-Path $out 'sdk'
$type = 'ChannelValueTasks'
$selectors = @('PendingChannelRead','PendingChannelWrite','PendingIteratorMove','PendingIteratorDispose')
$failures = [Collections.Generic.List[string]]::new()

dotnet build "$PSScriptRoot/$type.csproj" -c Release --artifacts-path $sdk --nologo -v:q
if ($LASTEXITCODE) { throw 'Building the ValueTask guest failed.' }

$suites = @(foreach ($framework in 'net10.0','net11.0') {
    $guest = Join-Path $sdk "bin/$type/release_$framework/$type.dll"
    $suite = @{Name = "$type-$framework"; Guest = $guest; Type = $type; Framework = $framework; Selectors = $selectors}
    try {
        & "$PSScriptRoot/../CoreClrOracle/compare-guest.ps1" -Guest $guest -GuestType $type `
            -Runner $runnerPath -OutputDirectory (Join-Path $out "managed-$framework") -Cases $selectors | Write-Host
    }
    catch {
        $failures.Add($_.Exception.Message)
    }
    $suite
})

if ($StagePlayer) {
    & "$PSScriptRoot/../MemoryViews/stage-player.ps1" -Runner $runnerPath -Suites $suites `
        -OutputDirectory (Join-Path $out 'player')
}
if ($failures.Count) { throw ($failures -join "`n") }
