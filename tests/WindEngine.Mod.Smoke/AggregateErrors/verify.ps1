param([string]$OutputDirectory, [string]$ModPackageVersion)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-game-aggregate' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdk = Join-Path $out 'sdk'
$flags = @('--artifacts-path', $sdk, '-c', 'Release', '-m:1', '--nologo', '-v:q')
dotnet build (Join-Path $PSScriptRoot 'AggregateErrors.csproj') @flags
if ($LASTEXITCODE) { throw 'Could not build the guest DLL.' }
$package = @()
if ($ModPackageVersion) { $package = @("-p:ModPackageVersion=$ModPackageVersion") }
dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') @flags @package
if ($LASTEXITCODE) { throw 'Could not build the mod runner.' }
$fixture = Join-Path $sdk 'bin/AggregateErrors/release/AggregateErrors.dll'
$runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
$clr = @(dotnet $fixture)
if ($LASTEXITCODE -or $clr -cnotcontains 'order=True' -or $clr -cnotcontains 'derived-catch=True') {
    throw 'Incomplete desktop CLR reference.'
}
$clr | Set-Content (Join-Path $out 'clr.log')
$wind = @(dotnet $runner $fixture WaveErrors Run default)
$code = $LASTEXITCODE
$wind | Set-Content (Join-Path $out 'wind.log')
if ($code -or ($wind -join "`n") -cne ($clr -join "`n")) { throw "Guest exception results differed. Compare the logs in $out." }
[ordered]@{
    guestSha256 = (Get-FileHash $fixture).Hash
    backendSha256 = (Get-FileHash (Join-Path (Split-Path $runner) 'WindEngine.Mod.DotNet.dll')).Hash
    matched = $wind.Count
} | ConvertTo-Json | Set-Content (Join-Path $out 'comparison.json')
Write-Output "All $($wind.Count) aggregate exception observations matched the CLR."
