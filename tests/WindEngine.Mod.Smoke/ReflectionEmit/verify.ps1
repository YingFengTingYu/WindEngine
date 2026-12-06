#Requires -Version 7.4
param(
    [string] $OutputDirectory = "$PSScriptRoot/../../../artifacts/mod-reflection-emit",
    [string] $Runner
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$sdk = Join-Path $output 'sdk'
dotnet build "$PSScriptRoot/ReflectionEmit.csproj" -c Release --artifacts-path $sdk --nologo -v:q
if (!$Runner) {
    dotnet build "$PSScriptRoot/../CoreClrOracle/WindRunner.csproj" -c Release --artifacts-path $sdk --nologo -v:q
    $Runner = "$sdk/bin/WindRunner/release/WindRunner.dll"
}
$Runner = (Resolve-Path -LiteralPath $Runner).Path
$guest = "$sdk/bin/ReflectionEmit/release/ReflectionEmit.dll"
$guestType = 'ReflectionEmitCases'

& "$PSScriptRoot/../CoreClrOracle/compare-guest.ps1" -Guest $guest -GuestType $guestType `
    -Runner $runner -OutputDirectory "$output/compare" `
    -Cases OpenDynamicScore, BoundDynamicScore, ScopedDynamicScore, InvalidDynamicMethods, FilteredHandlers, ManagedIndirectCall, TypeBuilderBasics, `
        TypeBuilderMemberMetadata, TypeBuilderGenericConstraints, TypeBuilderGenericMapping, TypeBuilderInstructionBudget

$policyResult = @(& dotnet $runner $guest $guestType DynamicMethodPolicy default 2>"$output/policy.stderr.log")
$policyExpected = @('owner visibility checks enforced', 'module visibility checks enforced',
    'restricted caller private score=45', 'external nonpublic access denied', 'raw IL unavailable',
    'native indirect calls unavailable', 'anonymous private access denied')
if (![Linq.Enumerable]::SequenceEqual([string[]]$policyResult, [string[]]$policyExpected)) {
    throw "Unexpected dynamic method policy. See $output/policy.stderr.log. Output: $($policyResult -join ', ')"
}
$policyResult | Set-Content "$output/policy.stdout.log"
Write-Output 'DynamicMethod permission restrictions passed.'

$PSNativeCommandUseErrorActionPreference = $false
$budgetResult = @(& dotnet $runner $guest $guestType TypeBuilderInstructionBudget instruction-budget:1024 2>"$output/budget.stderr.log")
$budgetExit = $LASTEXITCODE
$budgetOutput = Get-Content -LiteralPath "$output/budget.stderr.log" -Raw
$budgetResult | Set-Content "$output/budget.stdout.log"
if ($budgetExit -eq 0 -or $budgetResult.Count -ne 1 -or $budgetResult[0] -cne 'starting emitted CountTo' -or
    !$budgetOutput.Contains("VmLimitException: Managed mod 'Adapter.dll' exceeded its execution budget of 1024 instructions.") -or
    !$budgetOutput.Contains('Game.EmitInstructionCounter.CountTo (IL_')) {
    throw "Unexpected emitted method budget result. See $output/budget.stderr.log."
}
Write-Output 'Emitted methods share the guest execution budget.'
