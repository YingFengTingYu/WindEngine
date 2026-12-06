#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string]$ExpressionLibrary,
    [string]$OutputDirectory = "$PSScriptRoot/../../../artifacts/dlr-next/binding",
    [ValidateSet('net8.0', 'net10.0')][string]$GuestTargetFramework = 'net10.0',
    [string]$ClrHost = 'dotnet',
    [string]$Runner,
    [switch]$DynamicModels,
    [switch]$PackageExpressionLibrary
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
. (Join-Path $PSScriptRoot '../AssemblyTypes/PlayerReplay/common.ps1')
$out = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$sdk = Join-Path $out 'sdk'
$build = @('-c', 'Release', '-m:1', '--nologo', '-v:q', '--artifacts-path', $sdk)
dotnet build "$PSScriptRoot/ExpressionProbe.csproj" @build -f $GuestTargetFramework
if (!$Runner) {
    dotnet build "$PSScriptRoot/../CoreClrOracle/WindRunner.csproj" @build
    $Runner = "$sdk/bin/WindRunner/release/WindRunner.dll"
}
$Runner = (Resolve-Path -LiteralPath $Runner).Path
$guestDirectory = Join-Path $sdk "bin/ExpressionProbe/release_$GuestTargetFramework"
$guest = Join-Path $guestDirectory 'ExpressionProbe.dll'
$clr = (Get-Command $ClrHost).Source
$wind = (Get-Command dotnet).Source
$guestType = 'ExpressionProbe'
$cases = if ($DynamicModels) {
    @('ExpandoDictionary', 'ExpandoDynamicMembers', 'GuestDynamicObjectMembers', 'GuestDynamicObjectIndexAndConvert')
} else {
    @('CallSiteExpressionRules', 'ReentrantCallSiteExpressionRules', 'RequiredCallSiteExpressionLibrary')
}

$inputLibrary = if ($PackageExpressionLibrary) { @{Dependencies = @($ExpressionLibrary)} } else { @{Libraries = @($ExpressionLibrary)} }
& "$PSScriptRoot/../CoreClrOracle/compare-guest.ps1" -Guest $guest -GuestType $guestType -Runner $Runner `
    -OutputDirectory "$out/comparison" -Cases $cases @inputLibrary -WindProfile extended -ClrHost $clr -WindHost $wind

if ($PackageExpressionLibrary) {
    $both = Invoke-ReplayProcess $wind @($Runner, $guest, $guestType, $cases[0], 'extended', $ExpressionLibrary, '--library', $ExpressionLibrary) $out "$out/shared-image"
    $expected = [IO.File]::ReadAllLines("$out/comparison/$($cases[0]).clr.stdout.log")
    if ($both.exit -or $both.errorText -or ![Linq.Enumerable]::SequenceEqual([string[]]$both.lines, $expected)) {
        throw "A package and game supplying the same expression library failed to share it. See $out/shared-image.stderr.log."
    }
    $changed = Join-Path $out 'ChangedExpressions.dll'
    $duplicate = Join-Path $out 'DuplicateExpressions.dll'
    $bytes = [IO.File]::ReadAllBytes($ExpressionLibrary)
    [IO.File]::WriteAllBytes($duplicate, $bytes)
    # Change a reserved DOS header byte while preserving the PE and CLI assembly identity.
    $bytes[0x30] = $bytes[0x30] -bxor 1
    [IO.File]::WriteAllBytes($changed, $bytes)

    $prefix = @($Runner, $guest, $guestType, $cases[0], 'extended')
    $rejections = @(
        @{ log = 'changed-image'; args = @($changed); error = "Unsupported bundled framework library 'System.Linq.Expressions'" },
        @{ log = 'duplicate-image'; args = @($ExpressionLibrary, $duplicate); error = "Duplicate bundled framework library 'System.Linq.Expressions'" },
        @{ log = 'conflicting-game-image'; args = @($ExpressionLibrary, '--library', $changed); error = "Duplicate or reserved assembly name 'System.Linq.Expressions'" }
    )
    foreach ($rejection in $rejections) {
        $log = Join-Path $out $rejection.log
        $result = Invoke-ReplayProcess $wind ($prefix + $rejection.args) $out $log
        if (!$result.exit -or ($result.lines -join "`n") -or !$result.errorText.Contains($rejection.error)) {
            throw "Unexpected bundled-library result. See $log.stderr.log."
        }
    }
    Write-Output 'Bundled library identity, duplicate handling and game-library sharing passed.'
}

$config = Get-Content -LiteralPath "$guestDirectory/ExpressionProbe.runtimeconfig.json" -Raw | ConvertFrom-Json -AsHashtable
$config.runtimeOptions.configProperties['System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported'] = $false
$runtimeConfig = Join-Path $out 'no-dynamic.runtimeconfig.json'
$config | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $runtimeConfig -Encoding utf8
$desktopArgs = @('exec', '--runtimeconfig', $runtimeConfig, '--depsfile', "$guestDirectory/ExpressionProbe.deps.json", $guest)
$desktopPolicy = Invoke-ReplayProcess $clr ($desktopArgs + 'CallSiteDynamicCodePolicy') $out "$out/desktop-policy"
$windPolicy = Invoke-ReplayProcess $wind @($Runner, $guest, $guestType, 'CallSiteDynamicCodePolicy', 'extended') $out "$out/wind-policy"
foreach ($policy in $desktopPolicy, $windPolicy) {
    if ($policy.exit -or $policy.errorText -or ($policy.lines -join "`n") -cne 'False') {
        throw 'Dynamic code was available during the interpreted comparison.'
    }
}
foreach ($case in $cases) {
    $disabled = Invoke-ReplayProcess $clr ($desktopArgs + $case) $out "$out/$case.nodynamic"
    $expected = [IO.File]::ReadAllLines("$out/comparison/$case.wind.stdout.log")
    if ($disabled.exit -or $disabled.errorText -or ![Linq.Enumerable]::SequenceEqual([string[]]$disabled.lines, $expected)) {
        throw "Desktop CLR without dynamic code differed for $case. See $out/$case.nodynamic.stderr.log."
    }
}
Write-Output 'Expression rule observations matched desktop CLR with dynamic code disabled.'

if (!$DynamicModels) {
    $withoutLibrary = Invoke-ReplayProcess $wind @($Runner, $guest, $guestType, 'RequiredCallSiteExpressionLibrary', 'extended') $out "$out/without-library"
    $diagnostic = 'This call-site binder requires an expression rule. Include a supported System.Linq.Expressions.dll in the mod package or supply a compatible image through WithLibraries.'
    $expected = @($diagnostic, $diagnostic, '2/0')
    if ($withoutLibrary.exit -or $withoutLibrary.errorText -or
        ![Linq.Enumerable]::SequenceEqual([string[]]$withoutLibrary.lines, [string[]]$expected)) {
        throw "Unexpected missing-library result. See $out/without-library.stdout.log."
    }
    Write-Output 'Missing-library policy passed for repeated expression rule requests.'
}
