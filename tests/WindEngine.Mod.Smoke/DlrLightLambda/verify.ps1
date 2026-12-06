#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string] $ClrHost,
    [Parameter(Mandatory)][string] $ExpressionLibrary,
    [string] $OutputDirectory = "$PSScriptRoot/../../../artifacts/mod-dlr-light-lambda"
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$sdk = Join-Path $output 'sdk'
dotnet build "$PSScriptRoot/DlrLightLambda.csproj" -c Release --artifacts-path $sdk --nologo -v:q
dotnet build "$PSScriptRoot/../CoreClrOracle/WindRunner.csproj" -c Release --artifacts-path $sdk --nologo -v:q
$guest = "$sdk/bin/DlrLightLambda/release"
$dependencies = @('Microsoft.Dynamic', 'Microsoft.Scripting', 'Microsoft.Scripting.Metadata') | ForEach-Object { "$guest/$_.dll" }

& "$PSScriptRoot/../CoreClrOracle/compare-guest.ps1" -Guest "$guest/DlrLightLambda.dll" -GuestType LightLambdaCases `
    -Runner "$sdk/bin/WindRunner/release/WindRunner.dll" -OutputDirectory "$output/compare" `
    -Cases Scoring,BoxValues -WindProfile extended -ClrHost $ClrHost -WindHost dotnet -Dependencies $dependencies `
    -Libraries $ExpressionLibrary
