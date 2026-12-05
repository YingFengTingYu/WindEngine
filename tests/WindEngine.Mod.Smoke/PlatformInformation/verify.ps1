#Requires -Version 7.4
[CmdletBinding()]
param([string] $OutputDirectory, [string] $WindEngineVersion)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-os-platform' }
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName

dotnet build "$PSScriptRoot/PlatformInformation.csproj" -c Release --artifacts-path "$output/fixture" --nologo -v:q
$versionProperty = @(if ($WindEngineVersion) { "-p:ModPackageVersion=$WindEngineVersion" })
dotnet build "$PSScriptRoot/../CoreClrOracle/WindRunner.csproj" -c Release --artifacts-path "$output/runner" --nologo -v:q @versionProperty
$guest = "$output/fixture/bin/PlatformInformation/release/PlatformInformation.dll"
$runner = "$output/runner/bin/WindRunner/release/WindRunner.dll"

foreach ($case in @{ Entry = 'Values'; Mode = 'default' }, @{ Entry = 'Host'; Mode = 'extended-system' }) {
    $clr = @(dotnet $guest $case.Entry)
    $wind = @(dotnet $runner $guest PlatformCases $case.Entry $case.Mode)
    if (($clr -join "`n") -cne ($wind -join "`n")) {
        throw "Platform case $($case.Entry) differed.`nCLR: $($clr -join '; ')`nWind: $($wind -join '; ')"
    }
    "Platform $($case.Entry) matched CLR under profile $($case.Mode)."
}

$PSNativeCommandUseErrorActionPreference = $false
$rejected = (dotnet $runner $guest PlatformCases Host default 2>&1) -join "`n"
if (!$LASTEXITCODE -or !$rejected.Contains("unavailable framework call 'System.Boolean System.Runtime.InteropServices.RuntimeInformation::IsOSPlatform(")) {
    throw "Default backend did not reject host platform detection.`n$rejected"
}
'Default backend rejected host platform detection.'
