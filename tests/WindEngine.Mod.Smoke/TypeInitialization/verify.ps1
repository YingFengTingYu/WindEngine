param([string]$FixtureRoot, [string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$FixtureRoot) { $FixtureRoot = Join-Path $repo 'artifacts/coreclr-contracts' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $FixtureRoot 'type-initialization' }
$output = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$archive = Join-Path $FixtureRoot 'archives/leanclr-9a8ce810b75da72cc0c0e55c2c21480f9287c64c'
$fixture = Join-Path $archive 'src/tests/runtime-regressions/RegressionFixtures.cs'
if ((Get-FileHash $fixture).Hash -ne 'B398B64F15A05F124AC3079626AFC4DB77177F7F00B58F4FCFBC83A878002C96') { throw 'Unexpected upstream regression source.' }
$sdk = Join-Path $output 'sdk'
dotnet build (Join-Path $PSScriptRoot 'TypeInitialization.csproj') "-p:RegressionFixtures=$fixture" --artifacts-path $sdk -c Release -m:1 --nologo -v:q
if ($LASTEXITCODE) { throw 'Guest build failed.' }
dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') --artifacts-path $sdk -c Release -m:1 --nologo -v:q
if ($LASTEXITCODE) { throw 'Wind runner build failed.' }
$guest = Join-Path $sdk 'bin/TypeInitialization/release/TypeInitialization.dll'
$cli = Join-Path $FixtureRoot 'archives/coreclr-runner/bin/leanrun.exe'
$bcl = Join-Path $archive 'out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0'
dotnet $guest *> (Join-Path $output 'desktop.log')
if ($LASTEXITCODE) { throw 'Desktop guest failed.' }
& $cli -l (Split-Path $guest) -l $bcl -e 'Observation::Run' TypeInitialization *> (Join-Path $output 'upstream.log')
if ($LASTEXITCODE) { throw "Upstream guest failed. See $output/upstream.log." }
dotnet (Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll') $guest Observation Run default *> (Join-Path $output 'wind.log')
if ($LASTEXITCODE) { throw "Wind guest failed. See $output/wind.log." }
$desktop = @(Get-Content (Join-Path $output 'desktop.log'))
$upstream = @(Get-Content (Join-Path $output 'upstream.log'))
$wind = @(Get-Content (Join-Path $output 'wind.log'))
$expected = Get-Content (Join-Path $PSScriptRoot 'expected.txt')
# The fixed upstream runtime leaves TypeInitializationException.TypeName empty.
$expectedUpstream = @(($expected -creplace '^(type|generic type|outer type)=.+$', '$1='); 'ok!')
if (($desktop -join "`n") -cne ($expected -join "`n") -or ($upstream -join "`n") -cne ($expectedUpstream -join "`n") -or
    ($desktop -join "`n") -cne ($wind -join "`n")) { throw "Unexpected initializer observations. See $output." }
[ordered]@{guestSha256=(Get-FileHash $guest).Hash; upstreamSourceSha256=(Get-FileHash $fixture).Hash;
    cliSha256=(Get-FileHash $cli).Hash; coreLibSha256=(Get-FileHash (Join-Path $bcl 'System.Private.CoreLib.dll')).Hash;
    desktop=$desktop; upstream=$upstream; wind=$wind} | ConvertTo-Json | Set-Content (Join-Path $output 'observations.json') -Encoding utf8
$desktop
