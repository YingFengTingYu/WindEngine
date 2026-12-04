#Requires -Version 7.4
[CmdletBinding()]
param(
    [string]$OutputDirectory,
    [string]$Runner,
    [string]$FrozenPackageManifest,
    [string]$X86Dotnet,
    [switch]$CompareLeanClr,
    [switch]$AllowDifferences,
    [switch]$StagePlayer
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$tests = (Split-Path -Parent $PSScriptRoot)
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/linked-list-contracts' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$flags = @('--artifacts-path', "$out/sdk", '-c', 'Release', '-m:1', '--nologo', '-v:q')
$selectors = 'Gameplay', 'NodeIdentity', 'Validation', 'ValueAliases', 'EnumeratorBounds', 'EnumeratorVersion',
    'EnumeratorIdentity', 'InterfacesCopyTo', 'LinqOperations', 'DerivedIdentityAndEquality', 'ReflectionClosedTypes'

dotnet build "$PSScriptRoot/LinkedListContracts.csproj" @flags
if ($LASTEXITCODE) { throw 'Building the LinkedList guest failed.' }

if ($Runner -and $FrozenPackageManifest) { throw 'Choose the existing runner or the frozen package manifest.' }
if (!$Runner) {
    $buildProperties = @()
    if ($FrozenPackageManifest) {
        $freeze = Get-Content -LiteralPath $FrozenPackageManifest -Raw | ConvertFrom-Json
        $buildProperties = @("-p:ModPackageVersion=$($freeze.version)")
    }
    dotnet build "$tests/CoreClrOracle/WindRunner.csproj" @flags @buildProperties
    if ($LASTEXITCODE) { throw 'Building the interpreter failed.' }
    $Runner = "$out/sdk/bin/WindRunner/release/WindRunner.dll"
}
$Runner = (Resolve-Path -LiteralPath $Runner).Path

if ($FrozenPackageManifest) {
    foreach ($id in 'WindEngine.Mod', 'WindEngine.Mod.DotNet') {
        $record = $freeze.packages | Where-Object id -CEQ $id
        $archive = Join-Path $repo "artifacts/packages/$($record.file)"
        if ((Get-FileHash -LiteralPath $archive).Hash -cne $record.sha256) { throw "$archive differs from the frozen manifest." }
        $zip = [IO.Compression.ZipFile]::OpenRead($archive)
        try {
            $entry = $zip.GetEntry("lib/net10.0/$id.dll").Open()
            try { $sha = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($entry)) }
            finally { $entry.Dispose() }
        } finally { $zip.Dispose() }
        if ((Get-FileHash -LiteralPath (Join-Path (Split-Path -Parent $Runner) "$id.dll")).Hash -cne $sha) {
            throw "$id in the runner differs from the frozen payload."
        }
    }
}

function Compare-ListGuest([string]$Guest, [string]$Directory, [string]$DesktopHost, [bool]$Lean) {
    $reportPath = Join-Path $Directory 'comparison.json'
    try {
        & "$tests/CoreClrOracle/compare-guest.ps1" -Guest $Guest -GuestType LinkedListCases -Runner $Runner `
            -Cases $selectors -OutputDirectory $Directory -ClrHost $DesktopHost -CompareLeanClr:$Lean | Out-Host
    } catch {
        if ($_.Exception.Message -notlike 'Fixture observations differ.*') { throw }
    }
    $observations = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
    if ($Lean) {
        foreach ($case in $observations.cases) {
            $outcome = if ($case.leanMatched) { 'matched' } else { 'different' }
            if (!$case.leanMatched -and $case.case -ceq 'LinqOperations') {
                $stderr = Get-Content -LiteralPath "$Directory/LinqOperations.lean.stderr.log" -Raw
                $leanOutput = @(Get-Content -LiteralPath "$Directory/LinqOperations.lean.stdout.log")
                $desktop = @(Get-Content -LiteralPath "$Directory/LinqOperations.clr.stdout.log")
                $prefix = @($desktop | Select-Object -First $leanOutput.Count)
                if ($stderr -match 'System\.PlatformNotSupportedException' -and
                    $desktop[$leanOutput.Count] -clike 'reversed query=*' -and ($leanOutput -join "`n") -ceq ($prefix -join "`n")) {
                    $outcome = 'unsupported-materialization'
                }
            }
            if (!$case.leanMatched -and $case.case -ceq 'InterfacesCopyTo') {
                $leanOutput = @(Get-Content -LiteralPath "$Directory/InterfacesCopyTo.lean.stdout.log")
                $leanReference = @((Get-Content -LiteralPath "$Directory/InterfacesCopyTo.clr.stdout.log") `
                    -creplace '^untyped numeric array=True$', 'untyped numeric array=ArgumentException/array') + 'ok!'
                if (($leanOutput -join "`n") -ceq ($leanReference -join "`n")) { $outcome = 'incompatible-numeric-array' }
            }
            $case | Add-Member -NotePropertyName leanOutcome -NotePropertyValue $outcome
        }
    }
    $observations
}

$reports = [ordered]@{}
$suites = foreach ($framework in 'net10.0', 'net11.0') {
    $guest = "$out/sdk/bin/LinkedListContracts/release_$framework/LinkedListContracts.dll"
    $reports[$framework] = [ordered]@{
        x64 = Compare-ListGuest $guest "$out/$framework/x64" 'dotnet' ($CompareLeanClr -and $framework -eq 'net10.0')
    }
    if ($X86Dotnet) { $reports[$framework].x86 = Compare-ListGuest $guest "$out/$framework/x86" $X86Dotnet $false }
    @{ Name = "LinkedListContracts-$framework"; Guest = $guest; Type = 'LinkedListCases'; Framework = $framework; Selectors = $selectors }
}

$hosts = if ($X86Dotnet) { 'x64', 'x86' } else { 'x64' }
$referenceParity = @(foreach ($selector in $selectors) {
    $observed = [ordered]@{}
    foreach ($framework in 'net10.0', 'net11.0') {
        foreach ($architecture in $hosts) {
            $observed["$framework/$architecture"] = (Get-FileHash -LiteralPath "$out/$framework/$architecture/$selector.clr.stdout.log").Hash
        }
    }
    [ordered]@{ case = $selector; matching = @($observed.Values | Sort-Object -Unique).Count -eq 1; stdoutSha256 = $observed }
})
$failures = @(
    foreach ($framework in 'net10.0', 'net11.0') {
        foreach ($architecture in $hosts) {
            foreach ($case in $reports[$framework][$architecture].cases) {
                if (!$case.windMatched -or $case.leanOutcome -ceq 'different') { "$framework/$architecture/$($case.case)" }
            }
        }
    }
    foreach ($case in ($referenceParity | Where-Object { !$_.matching })) { "desktop parity/$($case.case)" }
)
$reports.desktopReferences = $referenceParity
$reports.failures = $failures
$reports | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath "$out/comparison.json"
if ($failures.Count -and !$AllowDifferences) {
    throw "LinkedList observations differ for $($failures -join ', '). See $out/comparison.json."
}
if ($StagePlayer) {
    & "$tests/MemoryViews/stage-player.ps1" -Runner $Runner -Suites $suites -OutputDirectory "$out/player"
}
Write-Output "Recorded LinkedList observations in $out/comparison.json."
