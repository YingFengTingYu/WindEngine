param([string]$FixtureRoot, [string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$FixtureRoot) { $FixtureRoot = Join-Path $repo 'artifacts/coreclr-contracts' }
$root = (Resolve-Path -LiteralPath $FixtureRoot).Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root 'official-coreclr-oracle/layout' }
$output = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$fixture = Join-Path $root 'Smoke/ManagedNet10.Smoke.dll'
$bcl = Join-Path $root 'archives/leanclr-9a8ce810b75da72cc0c0e55c2c21480f9287c64c/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0'
dotnet build (Join-Path $PSScriptRoot 'LayoutProbe.csproj') -c Release "-p:SmokeFixture=$fixture" -m:1 --artifacts-path (Join-Path $output 'sdk') -p:NuGetAudit=false --nologo -v:q
if ($LASTEXITCODE) { throw 'Building the metadata observation failed.' }
$dll = Join-Path $output 'sdk/bin/LayoutProbe/release/LayoutProbe.dll'
if ((Get-FileHash $fixture).Hash -ne (Get-FileHash (Join-Path (Split-Path $dll) 'ManagedNet10.Smoke.dll')).Hash) { throw 'Fixture DLL mismatch.' }
dotnet $dll *> (Join-Path $output 'desktop.log')
if ($LASTEXITCODE) { throw 'Desktop observation failed.' }
& (Join-Path $root 'archives/coreclr-runner/bin/leanrun.exe') -l (Split-Path $dll) -l $bcl -e 'LayoutProbe::Describe' LayoutProbe *> (Join-Path $output 'official.log')
if ($LASTEXITCODE) { throw 'CLI observation failed.' }
dotnet build (Join-Path $PSScriptRoot 'WindRunner.csproj') -c Release -m:1 --artifacts-path (Join-Path $output 'sdk') -p:NuGetAudit=false --nologo -v:q
if ($LASTEXITCODE) { throw 'Building the Wind observation host failed.' }
$runner = Join-Path $output 'sdk/bin/WindRunner/release/WindRunner.dll'
$pairs = [ordered]@{default='desktop'; pseudo='official'}
foreach ($mode in $pairs.Keys) {
    $wind = Join-Path $output "wind-$mode.log"
    dotnet $runner $dll LayoutProbe Describe $mode $fixture *> $wind
    if ($LASTEXITCODE) { throw "Wind $mode failed. See $wind." }
}
$observations = foreach ($runtime in @('desktop','official','wind-default','wind-pseudo')) {
    if ($runtime -ne 'desktop') { '' }
    $runtime
    Get-Content (Join-Path $output "$runtime.log")
}
$observations | Set-Content (Join-Path $output 'layout-observations.txt') -Encoding utf8
$observations

foreach ($mode in $pairs.Keys) {
    $reference = @(Get-Content (Join-Path $output ($pairs[$mode] + '.log')) | Where-Object { $_ -cmatch '^(Type\.|type\.|field\.)' })
    $actual = @(Get-Content (Join-Path $output "wind-$mode.log"))
    if ($reference.Count -ne 8 -or ![string]::Equals(($actual -join "`n"), ($reference -join "`n"), [StringComparison]::Ordinal)) {
        throw "Wind $mode layout output differs from $($pairs[$mode]). See $output."
    }
}
