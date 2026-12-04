param([string]$OutputDirectory, [string]$RuntimePackDirectory, [switch]$StagePlayer, [string]$WindRunner)

$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/framework-il-libraries' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdk = Join-Path $out 'sdk'
$hostProject = Join-Path $PSScriptRoot 'FrameworkIlLibraries.csproj'
$guestProject = Join-Path $PSScriptRoot 'Guest/FrameworkIlGuest.csproj'
$options = @('--artifacts-path', $sdk, '-c', 'Release', '-m:1', '--nologo', '-v:q')
dotnet build $hostProject @options
if ($LASTEXITCODE) { throw 'Framework IL host build failed.' }
dotnet build $guestProject @options
if ($LASTEXITCODE) { throw 'Framework IL guest build failed.' }
if (!$RuntimePackDirectory) {
    $packageRoot = (dotnet msbuild $hostProject "-p:ArtifactsPath=$sdk" -getProperty:NuGetPackageRoot).Trim()
    $RuntimePackDirectory = Join-Path $packageRoot 'microsoft.netcore.app.runtime.win-x64/10.0.15/runtimes/win-x64/lib/net10.0'
}
$RuntimePackDirectory = (Resolve-Path -LiteralPath $RuntimePackDirectory).Path
$launcher = Join-Path $sdk 'bin/FrameworkIlLibraries/release/FrameworkIlLibraries.dll'
$guest = Join-Path $sdk 'bin/FrameworkIlGuest/release/FrameworkIlGuest.dll'
dotnet --fx-version 10.0.15 $launcher $guest $RuntimePackDirectory | Tee-Object -FilePath (Join-Path $out 'comparison.log')
if ($LASTEXITCODE) { throw 'Framework IL comparison failed.' }

if ($StagePlayer) {
    if (!$WindRunner) {
        dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') @options
        if ($LASTEXITCODE) { throw 'The portable case adapter tool did not build.' }
        $WindRunner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
    }
    $WindRunner = (Resolve-Path -LiteralPath $WindRunner).Path
    $stage = [IO.Directory]::CreateDirectory((Join-Path $out 'player')).FullName
    $libraries = [IO.Directory]::CreateDirectory((Join-Path $stage 'game-libraries')).FullName
    $fixture = Join-Path $stage 'FrameworkIlGuest.dll'
    $adapter = Join-Path $stage 'FrameworkIl.Adapter.dll'
    Copy-Item -LiteralPath $guest -Destination $fixture -Force
    Copy-Item -LiteralPath (Join-Path $RuntimePackDirectory 'System.Collections.dll') -Destination $libraries -Force
    dotnet $WindRunner --emit-adapter $fixture PortableReplay Observe $adapter
    if ($LASTEXITCODE) { throw 'Could not emit the Framework IL player adapter.' }
    $expected = @(dotnet --fx-version 10.0.15 $launcher --observe $fixture)
    if ($LASTEXITCODE -or $expected.Count -ne 10) { throw 'The CLR player observation is incomplete.' }
    $expected | Set-Content -LiteralPath (Join-Path $stage 'desktop.log') -Encoding utf8
    @('FrameworkIlLibraries-net10.0/Observe', 'FrameworkIlGuest.dll', 'FrameworkIl.Adapter.dll', 'framework-il', 'desktop.log') -join "`t" |
        Set-Content -LiteralPath (Join-Path $stage 'cases.tsv') -Encoding utf8
    Write-Output "Staged one portable replay case in $stage/cases.tsv."
}
