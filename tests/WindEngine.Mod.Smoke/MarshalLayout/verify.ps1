param([string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
$root = Join-Path $repo 'artifacts'
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root 'standalone-contracts/field-layout' }
$output = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$fixture = Join-Path $root 'standalone-contracts/guests/StructMarshalTests/StructMarshalTests.dll'
$archive = Join-Path $root 'coreclr-contracts/archives'
$cli = Join-Path $archive 'coreclr-runner/bin/leanrun.exe'
$bcl = Join-Path $archive 'leanclr-9a8ce810b75da72cc0c0e55c2c21480f9287c64c/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0'
$sdk = Join-Path $output 'sdk'
dotnet build (Join-Path $PSScriptRoot 'MarshalLayout.csproj') "-p:StructFixture=$fixture" --artifacts-path $sdk -c Release -m:1 --nologo -v:q
if ($LASTEXITCODE) { throw 'Guest build failed. Prepare the upstream DLL with StandaloneContracts/verify.ps1.' }
dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') --artifacts-path $sdk -c Release -m:1 --nologo -v:q
if ($LASTEXITCODE) { throw 'Wind runner build failed.' }
$guest = Join-Path $sdk 'bin/MarshalLayout/release/MarshalLayout.dll'
dotnet $guest *> (Join-Path $output 'desktop.log')
if ($LASTEXITCODE) { throw "Desktop guest failed. See $output." }
dotnet $guest nulls *>> (Join-Path $output 'desktop.log')
if ($LASTEXITCODE) { throw "Desktop null-argument check failed. See $output." }
& $cli -l (Split-Path $guest) -l (Split-Path $fixture) -l $bcl -e 'Observation::Run' MarshalLayout *> (Join-Path $output 'upstream.log')
if ($LASTEXITCODE) { throw "Upstream guest failed. See $output." }
dotnet (Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll') $guest Observation Run default $fixture *> (Join-Path $output 'wind.log')
if ($LASTEXITCODE) { throw "Wind guest failed. See $output." }
dotnet (Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll') $guest Observation RunNullArguments default $fixture *>> (Join-Path $output 'wind.log')
if ($LASTEXITCODE) { throw "Wind null-argument check failed. See $output." }
$desktop = @(Get-Content (Join-Path $output 'desktop.log'))
$upstream = @(Get-Content (Join-Path $output 'upstream.log'))
$wind = @(Get-Content (Join-Path $output 'wind.log'))
$expectedUpstream = @(($desktop[0..18] -creplace '^generic closed field=1$', 'generic closed field threw ArgumentException'); 'ok!')
if ($desktop.Count -ne 25 -or ($upstream -join "`n") -cne ($expectedUpstream -join "`n") -or ($wind -join "`n") -cne ($desktop -join "`n")) {
    throw "Unexpected layout observations. See $output."
}
$original = [ordered]@{}
$runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
foreach ($entry in @('PlainLayout','Packing','ScalarConversions')) {
    dotnet $fixture $entry *> (Join-Path $output "$entry.desktop.log")
    $desktopExit = $LASTEXITCODE
    & $cli -l (Split-Path $fixture) -l $bcl -e "StructMarshalTests.Program::$entry" StructMarshalTests *> (Join-Path $output "$entry.upstream.log")
    $officialExit = $LASTEXITCODE
    dotnet $runner $fixture StructMarshalTests.Program $entry default *> (Join-Path $output "$entry.wind.log")
    $windExit = $LASTEXITCODE
    if ($desktopExit -ne 0 -or $officialExit -ne 0 -or $windExit -ne 0) { throw "Original upstream selector $entry failed. See $output." }
    $original[$entry] = [ordered]@{desktop=$desktopExit;upstream=$officialExit;wind=$windExit}
}
[ordered]@{guestSha256=(Get-FileHash $guest).Hash; upstreamFixtureSha256=(Get-FileHash $fixture).Hash;
    cliSha256=(Get-FileHash $cli).Hash; desktop=$desktop; upstream=$upstream; wind=$wind; originalSelectorExitCodes=$original} |
    ConvertTo-Json | Set-Content (Join-Path $output 'observations.json') -Encoding utf8
$desktop
