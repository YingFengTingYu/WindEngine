param([string] $OutputDirectory)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-hook-structures' }
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$artifacts = Join-Path $output 'build'

dotnet build "$repo/tools/WindEngine.Mod.Build/WindEngine.Mod.Build.csproj" -c Release --artifacts-path $artifacts --nologo -v:q
if ($LASTEXITCODE) { throw 'Could not build the weaver.' }
dotnet build "$PSScriptRoot/HookStructures.csproj" -c Release --artifacts-path $artifacts --nologo -v:q
if ($LASTEXITCODE) { throw 'Could not build the gameplay and mod runtimes.' }

$version = (dotnet --version).Trim()
$sdk = dotnet --list-sdks | Where-Object { $_.StartsWith("$version [") } | Select-Object -First 1
if ($sdk -notmatch '\[(.+)\]$') { throw "Could not locate .NET SDK $version." }
$csc = Join-Path $Matches[1] "$version/Roslyn/bincore/csc.dll"
$ref = Get-ChildItem (Join-Path (Split-Path $Matches[1] -Parent) 'packs/Microsoft.NETCore.App.Ref') -Directory |
    Where-Object Name -Like '10.*' | Sort-Object { [version] ($_.Name -split '-')[0] } -Descending | Select-Object -First 1
if (!$ref) { throw 'Could not locate the .NET 10 reference pack.' }
$runtime = Join-Path $ref.FullName 'ref/net10.0/System.Runtime.dll'
$player = Join-Path $artifacts 'bin/HookStructures/release'
$api = Join-Path $player 'WindEngine.Mod.dll'
$weaver = Join-Path $artifacts 'bin/WindEngine.Mod.Build/release/WindEngine.Mod.Build.dll'
$references = Join-Path $output 'references.txt'
$inputImage = Join-Path $artifacts 'obj/HookStructures/release/HookStructures.dll'
$wovenImage = Join-Path $player 'HookStructures.dll'
Set-Content -LiteralPath $references -Value @($api, $runtime)
dotnet $weaver $inputImage $wovenImage $references
if ($LASTEXITCODE) { throw 'Could not weave the structure hooks.' }

$fixtures = foreach ($variant in 'INITIAL', 'RELOADED', 'MISMATCH') {
    $guest = Join-Path ([IO.Directory]::CreateDirectory((Join-Path $output $variant)).FullName) 'Guest.dll'
    dotnet $csc /nologo /noconfig /nostdlib /target:library /optimize+ /nowarn:1701 "/define:$variant" `
        "/reference:$api" "/reference:$runtime" "/out:$guest" "$PSScriptRoot/Guest.cs.txt" | Out-Host
    if ($LASTEXITCODE) { throw "Could not build the $variant DLL mod." }
    $guest
}

dotnet $wovenImage @fixtures
if ($LASTEXITCODE) { throw 'Structure hook replay failed.' }

foreach ($variant in 'REFERENCE', 'NESTED', 'OVERLAP') {
    $invalid = Join-Path $output "$variant.dll"
    dotnet $csc /nologo /noconfig /nostdlib /target:library /nowarn:1701 "/define:$variant" `
        "/reference:$api" "/reference:$runtime" "/out:$invalid" "$PSScriptRoot/Rejected.cs.txt"
    if ($LASTEXITCODE) { throw "Could not build the invalid $variant fixture." }

    $log = dotnet $weaver $invalid (Join-Path $output "$variant.woven.dll") $references 2>&1 | Out-String
    if ($LASTEXITCODE -eq 0 -or $log -notmatch 'Unsupported \[ModHook\] structure') {
        throw "Expected an unsupported structure diagnostic for $variant. $log"
    }
}
Write-Output 'Stopped reference fields, nested fields and overlapping layouts during weaving.'
