#Requires -Version 7.4
param(
    [string]$OutputDirectory,
    [string]$Runner,
    [string]$X86Dotnet,
    [switch]$CompareLeanClr
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$tests = Split-Path -Parent $PSScriptRoot
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
$oracle = Join-Path $tests 'CoreClrOracle'
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/array-pool-contracts' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$dotnet = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$flags = @('--artifacts-path', "$out/sdk", '-c', 'Release', '-m:1', '--nologo', '-v:q')
$cases = 'LengthsAndIdentity', 'ReferenceClearing', 'GenericValues', 'InvalidArguments', 'NearBudget'

& $dotnet build "$PSScriptRoot/Guest/ArrayPoolContracts.csproj" @flags
if ($LASTEXITCODE) { throw 'Building the array pool guest failed.' }
if (!$Runner) {
    & $dotnet build "$oracle/WindRunner.csproj" @flags
    if ($LASTEXITCODE) { throw 'Building the interpreter failed.' }
    $Runner = "$out/sdk/bin/WindRunner/release/WindRunner.dll"
}
$Runner = (Resolve-Path -LiteralPath $Runner).Path
$runnerDirectory = Split-Path -Parent $Runner

& $dotnet build "$PSScriptRoot/Isolation/ArrayPoolIsolation.csproj" @flags "-p:WindRunnerDirectory=$runnerDirectory"
if ($LASTEXITCODE) { throw 'Building the array pool isolation host failed.' }
$isolationHost = "$out/sdk/bin/ArrayPoolIsolation/release/ArrayPoolIsolation.dll"

$hosts = [ordered]@{ x64 = $dotnet }
if ($X86Dotnet) { $hosts.x86 = (Resolve-Path -LiteralPath $X86Dotnet).Path }
foreach ($framework in 'net10.0', 'net11.0') {
    $guest = "$out/sdk/bin/ArrayPoolContracts/release_$framework/ArrayPoolContracts.dll"
    foreach ($architecture in $hosts.Keys) {
        $runtime = $hosts[$architecture]
        $result = "$out/$framework/$architecture"
        $lean = $CompareLeanClr -and $framework -eq 'net10.0' -and $architecture -eq 'x64'
        $comparison = @{
            Guest = $guest; GuestType = 'PoolProbe'; Runner = $Runner; Cases = $cases
            OutputDirectory = $result; ClrHost = $runtime; CompareLeanClr = $lean
        }
        & "$oracle/compare-guest.ps1" @comparison

        $adapter = "$result/Isolation.adapter.dll"
        & $dotnet $Runner --emit-adapter $guest PoolProbe Isolation $adapter
        if ($LASTEXITCODE) { throw 'Array pool isolation adapter generation failed.' }
        $observed = @(& $runtime $isolationHost $guest $adapter)
        [IO.File]::WriteAllLines("$result/isolation.stdout.log", [string[]]$observed)
        if ($LASTEXITCODE -or ($observed -join ',') -cne 'empty,retained,empty,retained,empty') {
            throw "Array pool isolation differed. See $result/isolation.stdout.log."
        }

        & $runtime $Runner $guest PoolProbe OutsideBudget default 1>"$result/limit.stdout.log" 2>"$result/limit.stderr.log"
        if (!$LASTEXITCODE -or (Get-Content -LiteralPath "$result/limit.stderr.log" -Raw) -notmatch
            'Array pool buffer exceeds the mod allocation budget') {
            throw "Array pool allocation budget differed. See $result/limit.stderr.log."
        }
    }
}
Write-Output "Array pool contracts and isolation verified in $out."
