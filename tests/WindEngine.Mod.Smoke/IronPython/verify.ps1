#Requires -Version 7.4
param(
    [string]$OutputDirectory = "$PSScriptRoot/../../../artifacts/ironpython-probe",
    [string[]]$Cases = @('Prerequisites', 'IntegerOperations'),
    [string]$ModPackageVersion,
    [string]$WindProfile = 'default'
)

$ErrorActionPreference = 'Stop'
$runnerProject = Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj'
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$sdk = Join-Path $output 'sdk'
dotnet build (Join-Path $PSScriptRoot 'IronPythonGuest.csproj') -c Release --artifacts-path $sdk --nologo -v:q
if ($LASTEXITCODE) { throw 'Could not build the IronPython guest.' }
dotnet build $runnerProject -c Release --artifacts-path $sdk --nologo -v:q "-p:ModPackageVersion=$ModPackageVersion"
if ($LASTEXITCODE) { throw 'Could not build the Wind runner.' }

$guestDirectory = Join-Path $sdk 'bin/IronPythonGuest/release'
$guest = Join-Path $guestDirectory 'IronPythonGuest.dll'
$runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
$dependencies = @('IronPython', 'IronPython.Modules', 'Microsoft.Dynamic', 'Microsoft.Scripting', 'Microsoft.Scripting.Metadata', 'Mono.Unix') |
    ForEach-Object { Join-Path $guestDirectory "$_.dll" }

& "$PSScriptRoot/../CoreClrOracle/compare-guest.ps1" -Guest $guest -GuestType IronPythonProbe -Runner $runner `
    -OutputDirectory (Join-Path $output 'comparison') -Cases $Cases -Dependencies $dependencies -WindProfile $WindProfile
