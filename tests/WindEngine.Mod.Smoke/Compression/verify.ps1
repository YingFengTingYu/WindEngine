#Requires -Version 7.4
param(
    [string] $OutputDirectory = "$PSScriptRoot/../../../artifacts/mod-compression",
    [string] $ProbePlayer,
    [string] $ModPackageVersion
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$sdk = Join-Path $output 'sdk'
dotnet build "$PSScriptRoot/Compression.csproj" -c Release --artifacts-path $sdk --nologo -v:q
dotnet build "$PSScriptRoot/../CoreClrOracle/WindRunner.csproj" -c Release --artifacts-path $sdk --nologo -v:q "-p:ModPackageVersion=$ModPackageVersion"
$guest = "$sdk/bin/Compression/release/Compression.dll"
$runner = "$sdk/bin/WindRunner/release/WindRunner.dll"

& "$PSScriptRoot/../CoreClrOracle/compare-guest.ps1" -Guest $guest -GuestType CompressionCases -Runner $runner `
    -OutputDirectory (Join-Path $output 'comparison') -Cases RoundTrip,Text,ZLib,Deflate,WireFormats,CompressionOptions -ProbePlayer $ProbePlayer

$PSNativeCommandUseErrorActionPreference = $false
function Assert-ReadLimit($case, $program, [string[]] $arguments) {
    $rejected = (& $program @arguments 2>&1) -join "`n"
    if (!$LASTEXITCODE -or !$rejected.Contains('Text stream read exceeds the guest block limit.')) {
        throw "Expected the stream read limit in $case.`n$rejected"
    }
}
foreach ($case in 'Expansion','ZLibExpansion','DeflateExpansion') {
    $length = dotnet $guest $case
    if ($LASTEXITCODE -or $length -cne '1179648') { throw "Unexpected CLR text expansion in $case." }
    Assert-ReadLimit $case dotnet @($runner, $guest, 'CompressionCases', $case, 'default')
    if ($ProbePlayer) {
        $adapter = Join-Path $output "$case.Adapter.dll"
        dotnet $runner --emit-adapter $guest CompressionCases $case $adapter
        if ($LASTEXITCODE) { throw "Could not build the adapter for $case." }
        Assert-ReadLimit $case $ProbePlayer @('--probe', $guest, $adapter, 'default')
    }
    Write-Output "$case reached the guest stream read limit."
}
