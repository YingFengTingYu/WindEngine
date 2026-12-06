#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string] $ExpressionLibrary,
    [Parameter(Mandatory)][string] $CSharpLibrary,
    [string] $OutputDirectory = "$PSScriptRoot/../../../artifacts/dlr-next/csharp-dynamic",
    [ValidateSet('net8.0', 'net10.0')][string] $GuestTargetFramework = 'net10.0',
    [string] $ClrHost = 'dotnet',
    [string] $Runner,
    [string] $ProbePlayer,
    [switch] $PackageLibraries,
    [string] $WindProfile = 'language-runtime',
    [string[]] $Cases = @('MarshalAsParameterValue', 'BinderDeclarationListInsertRange', 'BinderUnmanagedConstraint', 'BinderMethodTypeParameterNamespace', 'CSharpDynamicMemberAccess',
        'CSharpDynamicMemberInvoke', 'CSharpDynamicInaccessibleMember')
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$out = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$sdk = Join-Path $out 'sdk'
$libraries = @($ExpressionLibrary, $CSharpLibrary) | ForEach-Object { (Resolve-Path -LiteralPath $_).Path }
$build = @('-c', 'Release', '-m:1', '--nologo', '-v:q', '--artifacts-path', $sdk)
dotnet build "$PSScriptRoot/ExpressionProbe.csproj" @build -f $GuestTargetFramework
if (!$Runner) {
    dotnet build "$PSScriptRoot/../CoreClrOracle/WindRunner.csproj" @build
    $Runner = "$sdk/bin/WindRunner/release/WindRunner.dll"
}
$guest = Join-Path $sdk "bin/ExpressionProbe/release_$GuestTargetFramework/ExpressionProbe.dll"
$libraryArgs = if ($PackageLibraries) { @{ Dependencies = $libraries } } else { @{ Libraries = $libraries } }
& "$PSScriptRoot/../CoreClrOracle/compare-guest.ps1" -Guest $guest -GuestType ExpressionProbe -Runner $Runner `
    -OutputDirectory (Join-Path $out 'comparison') -Cases $Cases -WindProfile $WindProfile -ClrHost $ClrHost -WindHost dotnet @libraryArgs `
    -ProbePlayer $ProbePlayer
