param([string]$LeanRun, [string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$parent = Split-Path $PSScriptRoot -Parent
$repo = (Get-Item $parent).Parent.Parent.Parent.FullName
$cache = Join-Path $repo 'artifacts/leanclr-conformance'
$bcl = Join-Path $cache 'source/leanclr-71e023be66f17e98f649c5316903b861a5f852bd/src/libraries/mono-4.5'
if (!$LeanRun) { $LeanRun = Join-Path $cache 'official-cli/build/bin/leanrun.exe' }
if (!(Test-Path $LeanRun) -or !(Test-Path $bcl)) { throw 'Run OfficialCli/compare.ps1 first to prepare the pinned LeanCLR runtime and Mono reference libraries.' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $cache 'mono-boundaries' }
$fixture = (New-Item -Type Directory -Force (Join-Path $OutputDirectory 'fixture')).FullName
$version = (dotnet --version).Trim()
$sdk = dotnet --list-sdks | Where-Object { $_.StartsWith("$version [") } | Select-Object -First 1
if ($sdk -notmatch '\[(.+)\]$') { throw "Could not locate installed .NET SDK $version." }
$csc = Join-Path $Matches[1] "$version/Roslyn/bincore/csc.dll"
$guest = Join-Path $fixture 'MonoEdges.dll'
dotnet $csc /nologo /noconfig /nostdlib /target:library /debug:portable /optimize+ "/r:$bcl/mscorlib.dll" "/out:$guest" (Join-Path $PSScriptRoot 'MonoEdges.cs.txt')
if ($LASTEXITCODE) { throw 'Could not build the Mono reference fixture.' }
& $LeanRun -l $fixture -l $bcl -e 'MonoEdges::Historical' MonoEdges
if ($LASTEXITCODE) { throw 'LeanCLR failed the historical boundary cases.' }
$build = Join-Path $OutputDirectory 'build'
dotnet build $parent -c Release --artifacts-path $build --nologo -v:q
if ($LASTEXITCODE) { throw 'Could not build the WindEngine probe.' }
$runner = Join-Path $build 'bin/Conformance/release/Conformance.dll'
foreach ($profile in 'default', 'mono') {
    $report = Join-Path $OutputDirectory $profile
    $options = @($guest, $report)
    if ($profile -eq 'mono') { $options += '--mono-compatibility' }
    dotnet $runner @options
    if ($LASTEXITCODE) { throw "Boundary probe failed to execute for $profile." }
    $rows = @(Get-Content -LiteralPath (Join-Path $report 'cases.jsonl') | ConvertFrom-Json)
    if ($rows.Count -ne 2) { throw "Expected both boundary groups for $profile." }
    foreach ($row in $rows) {
        $legacy = $row.Name.Contains('::Historical()')
        if (($null -eq $row.Clr) -eq $legacy -or ($null -eq $row.Vm) -ne ($legacy -eq ($profile -eq 'mono'))) {
            throw "Unexpected result for $profile, $($row.Name), CLR [$($row.Clr)] VM [$($row.Vm)]."
        }
    }
}
Write-Host 'Pinned LeanCLR, desktop CLR and both mod VM profiles matched their expected boundaries.'
