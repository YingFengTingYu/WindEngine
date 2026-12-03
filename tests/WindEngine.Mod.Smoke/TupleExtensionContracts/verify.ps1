#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string]$Runner,
    [string]$FrozenRunner,
    [string]$OutputDirectory,
    [switch]$CompareLeanClr,
    [switch]$StagePlayer
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/../../..").Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-tuple-layouts/extensions' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$runnerPath = (Resolve-Path -LiteralPath $Runner).Path
$oracle = Join-Path $PSScriptRoot '../CoreClrOracle'
$sdk = Join-Path $out 'sdk'
$type = 'TupleExtensionContracts'
$generated = Join-Path $out 'GeneratedCases.cs'

& "$PSScriptRoot/generate.ps1" -OutputFile $generated
dotnet build "$PSScriptRoot/$type.csproj" -c Release --artifacts-path $sdk --nologo -v:q "-p:GeneratedTupleCases=$generated"
if ($LASTEXITCODE) { throw 'Building the TupleExtensions guest failed.' }

$suites = @(foreach ($framework in 'net10.0', 'net11.0') {
    $guest = Join-Path $sdk "bin/$type/release_$framework/$type.dll"
    $selectors = @(dotnet $runnerPath --selectors $guest $type)
    if ($LASTEXITCODE -or $selectors.Count -ne 67) { throw "Expected 63 overloads and four edge selectors in $guest." }
    @{ Name = "$type-$framework"; Guest = $guest; Type = $type; Framework = $framework; Selectors = $selectors }
})

$backends = [ordered]@{}
if ($FrozenRunner) { $backends.frozen = (Resolve-Path -LiteralPath $FrozenRunner).Path }
$backends.source = $runnerPath
$failures = [Collections.Generic.List[string]]::new()
foreach ($backend in $backends.Keys) {
    foreach ($suite in $suites) {
        $framework = $suite.Framework
        $directory = Join-Path $out "$backend-$framework"
        $parameters = @{
            Guest = $suite.Guest; GuestType = $suite.Type; Cases = $suite.Selectors
            Runner = $backends[$backend]; OutputDirectory = $directory
            CompareLeanClr = $CompareLeanClr -and $framework -eq 'net10.0' -and $backend -eq 'source'
        }
        try {
            & "$oracle/compare-guest.ps1" @parameters | Write-Host
        }
        catch {
            if ($backend -eq 'frozen' -and $_.Exception.Message.StartsWith('Fixture observations differ.', [StringComparison]::Ordinal)) {
                Write-Host $_.Exception.Message
            }
            else {
                $failures.Add($_.Exception.Message)
            }
        }
    }
}

if ($StagePlayer) {
    & "$PSScriptRoot/../MemoryViews/stage-player.ps1" -Runner $runnerPath -Suites $suites -OutputDirectory (Join-Path $out 'player')
}
if ($failures.Count) { throw ($failures -join [Environment]::NewLine) }
