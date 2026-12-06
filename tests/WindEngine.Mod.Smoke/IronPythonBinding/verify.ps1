#Requires -Version 7.4
param(
    [string]$OutputDirectory = "$PSScriptRoot/../../../artifacts/ipy6-callsite/binding",
    [string[]]$Cases = @('CallSiteDelegates', 'DynamicBinderMetadata', 'ScopeStorageAccess', 'ExceptionData', 'RuleDependencies'),
    [ValidateSet('net8.0', 'net10.0')][string]$GuestTargetFramework = 'net10.0',
    [string]$ModPackageVersion,
    [string]$WindProfile = 'extended-system',
    [string[]]$Libraries = @(),
    [switch]$ThunkOnly,
    [switch]$CheckDesktopWithoutDynamicCode
)

$ErrorActionPreference = 'Stop'
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdk = Join-Path $out 'sdk'
$build = @('-c', 'Release', '-m:1', '--nologo', '-v:q', '--artifacts-path', $sdk)
$project = if ($ThunkOnly) { 'DelegateThunk' } else { 'IronPythonBinding' }
$guestType = if ($ThunkOnly) { 'DelegateThunkMain' } else { 'IronPythonBindingProbe' }
if ($ThunkOnly -and !$PSBoundParameters.ContainsKey('Cases')) { $Cases = @('ObjectArrayDelegate') }
dotnet build (Join-Path $PSScriptRoot "$project.csproj") @build -f $GuestTargetFramework
if ($LASTEXITCODE) { throw 'Could not build the DLR binding guest.' }
if ($ModPackageVersion) { $build += "-p:ModPackageVersion=$ModPackageVersion" }
dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') @build
if ($LASTEXITCODE) { throw 'Could not build the Wind runner.' }

$guestDirectory = Join-Path $sdk "bin/$project/release_$GuestTargetFramework"
$guest = Join-Path $guestDirectory "$project.dll"
$runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
$dependencies = @(if (!$ThunkOnly) {
    'IronPython', 'IronPython.Modules', 'Microsoft.Dynamic', 'Microsoft.Scripting', 'Microsoft.Scripting.Metadata', 'Mono.Unix' |
        ForEach-Object { Join-Path $guestDirectory "$_.dll" }
})
$comparison = Join-Path $out 'comparison'
$disabledOutputs = @{}

if ($CheckDesktopWithoutDynamicCode) {
    . (Join-Path $PSScriptRoot '../AssemblyTypes/PlayerReplay/common.ps1')
    $dotnet = (Get-Command dotnet).Source
    $config = Get-Content -LiteralPath (Join-Path $guestDirectory "$project.runtimeconfig.json") -Raw | ConvertFrom-Json -AsHashtable
    $config.runtimeOptions.configProperties['System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported'] = $false
    $runtimeConfig = Join-Path $out 'no-dynamic.runtimeconfig.json'
    $config | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $runtimeConfig -Encoding utf8
    $baseline = @('exec', '--runtimeconfig', $runtimeConfig, '--depsfile', (Join-Path $guestDirectory "$project.deps.json"), $guest)
    $mode = Invoke-ReplayProcess $dotnet ($baseline + 'DynamicCodePolicy') $out (Join-Path $out 'DynamicCodePolicy')
    if ($mode.exit -or ($mode.lines -join "`n") -cne 'False') { throw 'The desktop CLR still permits dynamic code.' }
    foreach ($case in $Cases) {
        $disabled = Invoke-ReplayProcess $dotnet ($baseline + $case) $out (Join-Path $out "$case.nodynamic")
        if ($disabled.exit -or $disabled.errorText) { throw "Desktop CLR with dynamic code disabled failed for $case." }
        $disabledOutputs[$case] = $disabled.lines
    }
}

try {
    & "$PSScriptRoot/../CoreClrOracle/compare-guest.ps1" -Guest $guest -GuestType $guestType -Runner $runner `
        -OutputDirectory $comparison -Cases $Cases -Dependencies $dependencies -WindProfile $WindProfile -Libraries $Libraries
}
finally {
    foreach ($case in $disabledOutputs.Keys) {
        $desktopLog = Join-Path $comparison "$case.clr.stdout.log"
        if ((Test-Path -LiteralPath $desktopLog) -and ![Linq.Enumerable]::SequenceEqual(
            [string[]]$disabledOutputs[$case], [IO.File]::ReadAllLines($desktopLog))) {
            throw "Disabling dynamic code changed desktop observations for $case. See $out."
        }
    }
}
