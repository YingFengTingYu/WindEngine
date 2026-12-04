param([string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/hook-references' }
$output = [IO.Path]::GetFullPath($OutputDirectory)

dotnet build (Join-Path $PSScriptRoot 'HookReferences.csproj') --artifacts-path $output -c Release -m:1 --nologo -v:q
if ($LASTEXITCODE) { throw 'Building the gameplay and callback assemblies failed.' }

$hostBin = Join-Path $output 'bin/HookReferences/release'
$hostImage = Join-Path $hostBin 'HookReferences.dll'
$weaver = Join-Path $output 'bin/WindEngine.Mod.Build/release/WindEngine.Mod.Build.dll'
$guest = Join-Path $output 'bin/HookReferenceGuest/release/HookReferenceGuest.dll'
$wovenBin = Join-Path $output 'woven'
New-Item -ItemType Directory -Force -Path $wovenBin | Out-Null
Copy-Item -Path (Join-Path $hostBin '*') -Destination $wovenBin -Recurse -Force
$wovenHost = Join-Path $wovenBin 'HookReferences.dll'
$references = Join-Path $wovenBin 'references.txt'
Set-Content -LiteralPath $references -Value (Join-Path $hostBin 'WindEngine.Mod.dll')

dotnet $weaver $hostImage $wovenHost $references
if ($LASTEXITCODE) { throw 'Weaving the gameplay assembly failed.' }

dotnet $wovenHost $guest
if ($LASTEXITCODE) { throw 'The hook reference verification failed.' }
