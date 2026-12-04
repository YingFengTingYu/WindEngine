#Requires -Version 7.4
param([string]$OutputDirectory)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
. (Join-Path $PSScriptRoot '../AssemblyTypes/PlayerReplay/common.ps1')
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-resource-manager/verification' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$hostPath = Join-Path $out 'host/bin/ResourceManagerContracts/release/ResourceManagerContracts.dll'
$guestDirectory = Join-Path $out 'guest/bin/CaseGuest/release'
$rawResources = Join-Path $out 'Raw.fr.resources'

dotnet build (Join-Path $PSScriptRoot 'ResourceManagerContracts.csproj') -c Release --artifacts-path "$out/host" --nologo -v:q
if ($LASTEXITCODE) { throw 'Could not build the package test host.' }
dotnet $hostPath --resource-table $rawResources
if ($LASTEXITCODE) { throw 'Could not produce the mixed string and non-string resource fixture.' }
dotnet build (Join-Path $PSScriptRoot 'Edges/CaseGuest.csproj') -c Release --artifacts-path "$out/guest" --nologo -v:q "-p:RawResources=$rawResources"
if ($LASTEXITCODE) { throw 'Could not build the desktop and guest fixtures.' }

function Replay($Name, [string[]]$Arguments) {
    $log = Join-Path $out $Name
    $run = Invoke-ReplayProcess (Get-Command dotnet).Source $Arguments $out $log
    if ($run.exit -or $run.errorText) { throw "$Name failed. See $log.stderr.log." }
    [IO.File]::ReadAllText("$log.stdout.log").ReplaceLineEndings("`n")
}

foreach ($entry in 'ResourceGuest', 'CaseGuest') {
    $desktop = Replay "$entry.clr" @("$guestDirectory/$entry.dll")
    $guest = Replay "$entry.vm" @($hostPath, 'normal', $guestDirectory, "$entry.dll")
    if ($desktop -cne $guest) { throw "Resource observations differ from CLR for $entry. See $out." }
}

$controls = Join-Path $out ("desktop-controls/" + [Guid]::NewGuid().ToString('N'))
function New-DesktopControl([string]$Mode) {
    $directory = [IO.Directory]::CreateDirectory((Join-Path $controls $Mode)).FullName
    foreach ($file in (Get-ChildItem -LiteralPath $guestDirectory -Recurse -File)) {
        $relative = [IO.Path]::GetRelativePath($guestDirectory, $file.FullName).Replace('\', '/')
        if ($relative.EndsWith('.resources.dll', [StringComparison]::Ordinal) -and
            ($Mode -eq 'without-localized' -or
                ($Mode -eq 'without-default-satellite' -and $relative -ceq 'fr/CaseGuest.resources.dll') -or
                ($Mode -eq 'one-satellite' -and $relative.StartsWith('fr-CA/', [StringComparison]::Ordinal)))) {
            continue
        }
        $target = Join-Path $directory $relative
        $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        Copy-Item -LiteralPath $file.FullName -Destination $target -Force
    }
    $directory
}

$withoutLocalized = New-DesktopControl 'without-localized'
$desktop = Replay 'without-localized.clr' @("$withoutLocalized/ResourceGuest.dll")
foreach ($mode in 'wrong-path','foreign-package') {
    $guest = Replay "$mode.vm" @($hostPath, $mode, $guestDirectory, 'ResourceGuest.dll')
    if ($desktop -cne $guest) { throw "$mode unexpectedly resolved another package or directory. See $out." }
}

$withoutDefaultSatellite = New-DesktopControl 'without-default-satellite'
$desktop = Replay 'without-default-satellite.clr' @("$withoutDefaultSatellite/CaseGuest.dll")
$guest = Replay 'without-default-satellite.vm' @($hostPath, 'no-default-satellite', $guestDirectory, 'CaseGuest.dll')
if ($desktop -cne $guest -or $desktop -notmatch 'MissingSatelliteAssemblyException') {
    throw "Neutral satellite failure differs from CLR. See $out."
}

foreach ($configuration in @(
    @{ mode = 'single-satellite'; selector = 'satellite' }
    @{ mode = 'multiple-satellites'; selector = 'satellites' }
)) {
    $mode = $configuration.mode
    $desktopDirectory = if ($mode -eq 'single-satellite') { New-DesktopControl 'one-satellite' } else { $guestDirectory }
    $desktop = Replay "$mode.clr" @("$desktopDirectory/CaseGuest.dll", $configuration.selector)
    $guest = Replay "$mode.vm" @($hostPath, $mode, $guestDirectory, 'CaseGuest.dll')
    if ($desktop -cne $guest) { throw "Assembly identity and satellite reflection differ from CLR for $mode. See $out." }
}

"VB and C# resource lookup, neutral fallback, satellite assembly identity and package isolation matched desktop CLR. See $out."
