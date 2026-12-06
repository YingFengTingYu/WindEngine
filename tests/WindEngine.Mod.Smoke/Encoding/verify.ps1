#Requires -Version 7.4
param([string] $OutputDirectory = "$PSScriptRoot/../../../artifacts/mod-encoding")

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$sdk = Join-Path $output 'sdk'
dotnet build "$PSScriptRoot/Encoding.csproj" -c Release --artifacts-path $sdk --nologo -v:q
dotnet build "$PSScriptRoot/../CoreClrOracle/WindRunner.csproj" -c Release --artifacts-path $sdk --nologo -v:q
$guest = "$sdk/bin/Encoding/release/Encoding.dll"
$runner = "$sdk/bin/WindRunner/release/WindRunner.dll"
$compare = "$PSScriptRoot/../CoreClrOracle/compare-guest.ps1"

& $compare -Guest $guest -GuestType EncodingCases -Runner $runner -OutputDirectory "$output/encoding" `
    -Cases DerivedState,DerivedVirtuals,Provider
& $compare -Guest $guest -GuestType EncodingCases -Runner $runner -OutputDirectory "$output/system" `
    -Cases ProviderSystemDefault -WindProfile extended-system

$expected = @(Get-Content "$output/encoding/Provider.clr.stdout.log")
$actual = @(dotnet $runner $guest EncodingCases Provider default --repeat)
$twice = $expected + $expected
if (($actual -join "`n") -cne ($twice -join "`n")) {
    throw 'Code pages registration carried over between mod sessions.'
}
'Code pages registration remained local to each mod session.'
