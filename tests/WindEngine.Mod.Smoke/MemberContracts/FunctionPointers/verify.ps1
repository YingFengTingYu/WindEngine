param([string]$OutputDirectory, [string]$Runner)

$ErrorActionPreference = 'Stop'
$tests = (Resolve-Path "$PSScriptRoot/../..").Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $tests '../../artifacts/mod-function-pointer-reflection' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$flags = @('--artifacts-path', "$out/sdk", '-c', 'Release', '-m:1', '--nologo', '-v:q')
dotnet build "$PSScriptRoot/FunctionPointers.csproj" @flags
if ($LASTEXITCODE) { throw 'Building the function pointer guest failed.' }
if (!$Runner) {
    dotnet build "$tests/CoreClrOracle/WindRunner.csproj" @flags
    if ($LASTEXITCODE) { throw 'Building the managed interpreter failed.' }
    $Runner = "$out/sdk/bin/WindRunner/release/WindRunner.dll"
}

$cases = 'Shapes', 'Conventions', 'ClosedSignatures', 'OrdinaryTypes', 'ModifiedSignatures', 'ModifiedIdentity',
    'ModifiedGenericChildren', 'FrameworkSignatures', 'InvokeScore'
foreach ($framework in 'net10.0', 'net11.0') {
    $guest = "$out/sdk/bin/FunctionPointers/release_$framework/FunctionPointers.dll"
    & "$tests/CoreClrOracle/compare-guest.ps1" -Guest $guest -GuestType FunctionPointers -Runner $Runner -Cases $cases -OutputDirectory "$out/$framework"
}
