#Requires -Version 7.4
param(
    [string]$OutputDirectory,
    [string]$Runner,
    [string]$X86Dotnet,
    [switch]$CompareLeanClr,
    [switch]$AllowDifferences,
    [switch]$StagePlayer
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$tests = Split-Path -Parent $PSScriptRoot
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/generic-math-contracts' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$flags = @('--artifacts-path', "$out/sdk", '-c', 'Release', '-m:1', '--nologo', '-v:q')
$selectors = 'GuestOperator', 'DefaultCheckedOperator', 'CustomCheckedOperator', 'Int32Operator', 'DoubleOperator',
    'CheckedOverflow', 'StaticProperty', 'BinaryInteger', 'Parsing', 'StaticDelegate', 'StaticFunctionPointer',
    'StaticConversionPointer', 'NumericAssignability', 'StaticInterfaceReflection', 'AwardRule',
    'NumericChecked', 'NumericConversions', 'NumericBinary', 'NumericParsing', 'NumericFloating'

dotnet build "$PSScriptRoot/GenericMathContracts.csproj" @flags
if ($LASTEXITCODE) { throw 'Building the generic math guest failed.' }
if (!$Runner) {
    dotnet build "$tests/CoreClrOracle/WindRunner.csproj" @flags
    if ($LASTEXITCODE) { throw 'Building the interpreter failed.' }
    $Runner = "$out/sdk/bin/WindRunner/release/WindRunner.dll"
}
$Runner = (Resolve-Path -LiteralPath $Runner).Path
$hosts = [ordered]@{ x64 = 'dotnet' }
if ($X86Dotnet) { $hosts.x86 = (Resolve-Path -LiteralPath $X86Dotnet).Path }

$reports = [ordered]@{}
$failures = @()
$leanDifferences = @()
$suites = foreach ($framework in 'net10.0', 'net11.0') {
    $guest = "$out/sdk/bin/GenericMathContracts/release_$framework/GenericMathContracts.dll"
    $reports[$framework] = [ordered]@{}
    foreach ($architecture in $hosts.Keys) {
        $directory = "$out/$framework/$architecture"
        $lean = $CompareLeanClr -and $framework -eq 'net10.0' -and $architecture -eq 'x64'
        try {
            & "$tests/CoreClrOracle/compare-guest.ps1" -Guest $guest -GuestType GenericMathProbe -Runner $Runner `
                -Cases $selectors -OutputDirectory $directory -ClrHost $hosts[$architecture] -CompareLeanClr:$lean | Out-Host
        } catch {
            if ($_.Exception.Message -notlike 'Fixture observations differ.*') { throw }
        }
        $report = Get-Content -LiteralPath "$directory/comparison.json" -Raw | ConvertFrom-Json
        $reports[$framework][$architecture] = $report
        foreach ($case in $report.cases) {
            if (!$case.windMatched) { $failures += "$framework/$architecture/$($case.case)" }
            if ($lean -and !$case.leanMatched) { $leanDifferences += $case.case }
        }
    }
    @{ Name = "GenericMathContracts-$framework"; Guest = $guest; Type = 'GenericMathProbe'; Framework = $framework; Selectors = $selectors }
}
$reports.failures = $failures
$reports.leanDifferences = $leanDifferences
$reports | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath "$out/comparison.json"
if ($failures.Count -and !$AllowDifferences) {
    throw "Generic math observations differ for $($failures -join ', '). See $out/comparison.json."
}
if ($StagePlayer) {
    & "$tests/MemoryViews/stage-player.ps1" -Runner $Runner -Suites $suites -OutputDirectory "$out/player"
}
Write-Output "Recorded generic math comparisons in $out/comparison.json."
