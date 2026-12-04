param([string]$OutputDirectory, [string]$Runner)

$ErrorActionPreference = 'Stop'
$tests = (Resolve-Path "$PSScriptRoot/../..").Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $tests '../../artifacts/mod-type-resolvers' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$flags = @('--artifacts-path', "$out/sdk", '-c', 'Release', '-m:1', '--nologo', '-v:q')
dotnet build "$PSScriptRoot/Resolvers.csproj" @flags
if ($LASTEXITCODE) { throw 'Building the package type lookup guest failed.' }
if (!$Runner) {
    dotnet build "$tests/CoreClrOracle/WindRunner.csproj" @flags
    if ($LASTEXITCODE) { throw 'Building the managed interpreter failed.' }
    $Runner = "$out/sdk/bin/WindRunner/release/WindRunner.dll"
}

$cases = 'Compose', 'NamesAndShapes', 'DefaultResolution', 'Missing', 'Reentry', 'InvalidConstruction',
    'ScopedArguments', 'CustomAssembly', 'DelegateOrder', 'FailureNames'
foreach ($framework in 'net10.0', 'net11.0') {
    $dir = "$out/sdk/bin/Resolvers/release_$framework"
    & "$tests/CoreClrOracle/compare-guest.ps1" -Guest "$dir/Resolvers.dll" -GuestType RuleNames -Runner $Runner -Cases $cases `
        -Dependencies "$dir/PrivateRules.dll" -OutputDirectory "$out/$framework"
}
