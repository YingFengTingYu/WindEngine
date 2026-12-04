#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string]$WindRunner,
    [Parameter(Mandatory)][string]$VerificationDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
. (Join-Path $PSScriptRoot '../AssemblyTypes/PlayerReplay/common.ps1')
$verification = (Resolve-Path -LiteralPath $VerificationDirectory).Path
$runner = (Resolve-Path -LiteralPath $WindRunner).Path
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$guest = Join-Path $verification 'guest/bin/CaseGuest/release'

foreach ($name in 'ResourceGuest.dll', 'CaseGuest.dll', 'fr/CaseGuest.resources.dll', 'fr/ResourceGuest.resources.dll',
    'fr-CA/ResourceGuest.resources.dll') {
    $file = Join-Path $out $name
    $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file))
    Copy-Item -LiteralPath (Join-Path $guest $name) -Destination $file -Force
}
Copy-Item -LiteralPath (Join-Path $verification 'ResourceGuest.clr.stdout.log'), (Join-Path $verification 'CaseGuest.clr.stdout.log'),
    (Join-Path $verification 'multiple-satellites.clr.stdout.log') -Destination $out -Force

$previousInvariant = $env:DOTNET_SYSTEM_GLOBALIZATION_INVARIANT
try {
    $env:DOTNET_SYSTEM_GLOBALIZATION_INVARIANT = '1'
    $arguments = @((Join-Path $guest 'ResourceGuest.dll'), 'invariant')
    $reference = Invoke-ReplayProcess (Get-Command dotnet).Source $arguments $out (Join-Path $out 'ResourceGuest.invariant.clr')
    if ($reference.exit -or $reference.errorText) { throw "The invariant desktop reference failed. See $out." }
} finally {
    $env:DOTNET_SYSTEM_GLOBALIZATION_INVARIANT = $previousInvariant
}

function New-Adapter($Name, $Dll, $Type, $Selector, $Expected, [string[]]$Dependencies = @()) {
    $adapter = "$Name.adapter.dll"
    dotnet $runner --emit-adapter (Join-Path $out $Dll) $Type $Selector (Join-Path $out $adapter)
    if ($LASTEXITCODE) { throw "Could not emit adapter for $Name." }
    (@($Name, $Dll, $adapter, 'default', $Expected) + $Dependencies) -join "`t"
}

$vbSatellites = @('fr/ResourceGuest.resources.dll=fr/ResourceGuest.resources.dll',
    'fr-CA/ResourceGuest.resources.dll=fr-CA/ResourceGuest.resources.dll')
$invariant = New-Adapter 'ResourceManager-Invariant' 'ResourceGuest.dll' 'ResourceGuest.Probe' 'ObserveInvariant' `
    'ResourceGuest.invariant.clr.stdout.log' $vbSatellites
$localized = @(
    New-Adapter 'ResourceManager-Localized' 'ResourceGuest.dll' 'ResourceGuest.Probe' 'ObserveLocalized' 'ResourceGuest.clr.stdout.log' `
        $vbSatellites
    New-Adapter 'ResourceManager-ContractErrors' 'CaseGuest.dll' 'Cases' 'Observe' 'CaseGuest.clr.stdout.log' `
        @('ResourceGuest.dll=ResourceGuest.dll', 'fr/CaseGuest.resources.dll=fr/CaseGuest.resources.dll',
          'fr/ResourceGuest.resources.dll=fr/ResourceGuest.resources.dll', 'fr-CA/ResourceGuest.resources.dll=fr-CA/ResourceGuest.resources.dll')
)
$invariant | Set-Content -LiteralPath (Join-Path $out 'invariant.tsv') -Encoding utf8
@($invariant) + $localized | Set-Content -LiteralPath (Join-Path $out 'cases.tsv') -Encoding utf8
New-Adapter 'ResourceManager-SatelliteReflection' 'CaseGuest.dll' 'Cases' 'ObserveSatellites' 'multiple-satellites.clr.stdout.log' `
    (@('ResourceGuest.dll=ResourceGuest.dll') + $vbSatellites) |
    Set-Content -LiteralPath (Join-Path $out 'reflection.tsv') -Encoding utf8
