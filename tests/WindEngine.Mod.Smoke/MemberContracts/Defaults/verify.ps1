param([string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-default-members' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdk = Join-Path $out 'sdk'
$flags = @('--artifacts-path', $sdk, '-c', 'Release', '-m:1', '--nologo', '-v:q')
dotnet build (Join-Path $PSScriptRoot 'Defaults.csproj') @flags
if ($LASTEXITCODE) { throw 'Guest build failed.' }
dotnet build (Join-Path $PSScriptRoot '../../CoreClrOracle/WindRunner.csproj') @flags
if ($LASTEXITCODE) { throw 'Interpreter build failed.' }
$guest = Join-Path $sdk 'bin/Defaults/release/Defaults.dll'
$runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
$clr = @(dotnet $guest)
if ($LASTEXITCODE -or $clr -cnotcontains 'reward=17' -or $clr -cnotcontains 'null=name') { throw 'Incomplete CLR reference.' }
$clr | Set-Content (Join-Path $out 'clr.log')
$wind = @(dotnet $runner $guest DefaultMembersCases Run default)
$exitCode = $LASTEXITCODE
$wind | Set-Content (Join-Path $out 'wind.log')
if ($exitCode -or ($wind -join "`n") -cne ($clr -join "`n")) { throw "Default member lookup differed. See $out." }
[ordered]@{ guestSha256 = (Get-FileHash $guest).Hash; observations = $wind.Count
    backendSha256 = (Get-FileHash (Join-Path (Split-Path $runner) 'WindEngine.Mod.DotNet.dll')).Hash
} | ConvertTo-Json | Set-Content (Join-Path $out 'comparison.json')
Write-Output "Matched all $($wind.Count) CLR observations."
