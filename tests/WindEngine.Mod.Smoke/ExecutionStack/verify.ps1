#Requires -Version 7.4
param([string] $OutputDirectory = "$PSScriptRoot/../../../artifacts/mod-execution-stack")

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$sdk = Join-Path $output 'sdk'
dotnet build "$PSScriptRoot/ExecutionStack.csproj" -c Release --artifacts-path $sdk --nologo -v:q
dotnet build "$PSScriptRoot/../CoreClrOracle/WindRunner.csproj" -c Release --artifacts-path $sdk --nologo -v:q
$guest = "$sdk/bin/ExecutionStack/release/ExecutionStack.dll"
$runner = "$sdk/bin/WindRunner/release/WindRunner.dll"

& "$PSScriptRoot/../CoreClrOracle/compare-guest.ps1" -Guest $guest -GuestType StackCases -Runner $runner `
    -OutputDirectory "$output/compare" -Cases Deep

$PSNativeCommandUseErrorActionPreference = $false
function Check-LimitedRun([string] $Case, [string] $Profile, [string] $Message) {
    $log = "$output/$Case-$($Profile.Replace(':', '-')).stderr.log"
    $stdout = @(dotnet $runner $guest StackCases $Case $Profile 2>$log)
    $exitCode = $LASTEXITCODE
    $errorTrace = Get-Content $log -Raw
    if ($exitCode -eq 0 -or $stdout.Count -ne 0 -or $errorTrace -notmatch $Message -or
        !$errorTrace.Contains('   at StackCases.Count (IL_')) {
        throw "Unexpected result from $Case under $Profile. See $log."
    }
}

Check-LimitedRun Deep 'language-runtime:96' 'configured limit of 96'
Check-LimitedRun Excessive default 'configured limit of 256|host execution stack limit'
'Default and explicit call limits stopped execution with guest traces.'
