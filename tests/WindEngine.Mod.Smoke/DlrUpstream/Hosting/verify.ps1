#Requires -Version 7.4
param(
    [Parameter(Mandatory)][Alias('ExpressionLibrary')][string[]] $Libraries,
    [switch] $PackageExpressionLibrary,
    [string] $Runner,
    [string] $ModPackageVersion,
    [string] $ProbePlayer,
    [string] $WindProfile = 'language-runtime',
    [string] $OutputDirectory = "$PSScriptRoot/../../../../artifacts/dlr-next/hosting/verification",
    [ValidateSet('BooleanMonitorField', 'Hosting', 'RuntimeScope', 'Objects', 'Classes', 'DelegateConversion', 'Events')]
    [string[]] $Cases = @('BooleanMonitorField', 'Hosting')
)

$ErrorActionPreference = 'Stop'
$libraryPaths = @($Libraries | ForEach-Object { (Resolve-Path -LiteralPath $_).Path })
$expressionPaths = @($libraryPaths | Where-Object { [IO.Path]::GetFileName($_) -eq 'System.Linq.Expressions.dll' })
if ($expressionPaths.Count -ne 1) { throw 'Supply exactly one System.Linq.Expressions.dll from a .NET 8 runtime.' }
$expressions = $expressionPaths[0]
$identity = [Reflection.AssemblyName]::GetAssemblyName($expressions)
if ($identity.Name -ne 'System.Linq.Expressions' -or $identity.Version.Major -ne 8) {
    throw 'Supply System.Linq.Expressions.dll from a .NET 8 runtime.'
}

$output = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdk = Join-Path $output 'sdk'
$build = @('-c', 'Release', '-m:1', '--artifacts-path', $sdk, '--nologo', '-v:q')
dotnet build (Join-Path $PSScriptRoot 'DlrHosting.csproj') @build
if ($LASTEXITCODE) { throw 'Could not build the DLR hosting guest.' }
if (!$Runner) {
    dotnet build (Join-Path $PSScriptRoot '../../CoreClrOracle/WindRunner.csproj') @build "-p:ModPackageVersion=$ModPackageVersion"
    if ($LASTEXITCODE) { throw 'Could not build the Wind runner.' }
    $Runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
}

$guestDirectory = Join-Path $sdk 'bin/DlrHosting/release'
$guest = Join-Path $guestDirectory 'DlrHosting.dll'
$dependencies = @('IronPython', 'IronPython.Modules', 'Microsoft.Dynamic', 'Microsoft.Scripting', 'Microsoft.Scripting.Metadata', 'Mono.Unix') |
    ForEach-Object { Join-Path $guestDirectory "$_.dll" }
if ($PackageExpressionLibrary) {
    $dependencies += $expressions
    $libraryPaths = @($libraryPaths | Where-Object { $_ -ne $expressions })
}

& "$PSScriptRoot/../../CoreClrOracle/compare-guest.ps1" -Guest $guest -GuestType DlrHostingProbe `
    -Runner $Runner -OutputDirectory (Join-Path $output 'comparison') -Cases $Cases -Dependencies $dependencies `
    -Libraries $libraryPaths -WindProfile $WindProfile -ProbePlayer $ProbePlayer
