param([string]$OutputDirectory)

$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/binder-modifiers' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdk = Join-Path $out 'sdk'
$flags = @('--artifacts-path', $sdk, '-c', 'Release', '-m:1', '--nologo', '-v:q')
$oracle = Join-Path $PSScriptRoot '../CoreClrOracle'
dotnet build (Join-Path $PSScriptRoot 'BinderModifiers.csproj') @flags
if ($LASTEXITCODE) { throw 'Binder modifier guest build failed.' }
dotnet build (Join-Path $oracle 'WindRunner.csproj') @flags
if ($LASTEXITCODE) { throw 'Wind runner build failed.' }

$runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
foreach ($framework in 'net10.0', 'net11.0') {
    $guest = Join-Path $sdk "bin/BinderModifiers/release_$framework/BinderModifiers.dll"
    & (Join-Path $oracle 'compare-guest.ps1') -Guest $guest -GuestType ModifierCases -Runner $runner `
        -OutputDirectory (Join-Path $out $framework) -Cases Values, Defaults, Selection, Invocation
}
