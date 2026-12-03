param(
    [switch]$PrepareOnly,
    [string]$Filter = '', [string]$OutputDirectory, [string]$ReferenceDirectory, [switch]$Strict,
    [string]$WebFixtures, [string]$Version, [string]$ModPackageVersion, [switch]$ExtendedBudget, [switch]$ExplicitGc, [switch]$SystemInformation,
    [switch]$GrantedProfile, [switch]$MonoCompatibility,
    [ValidateSet('CoreTests', 'CorlibTests', 'AotTests', 'ILTests', 'GcTests')]
    [string[]]$Suite = @('CoreTests')
)
$ErrorActionPreference = 'Stop'
if ($WebFixtures -and ($Suite.Count -ne 1 -or $Suite[0] -ne 'CoreTests' -or $Filter -or $ExtendedBudget -or $ExplicitGc -or $SystemInformation -or $GrantedProfile -or $MonoCompatibility)) {
    throw 'Web fixtures use the fixed CoreTests manifest.'
}
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
$cache = Join-Path $repo 'artifacts/leanclr-conformance'
if ($GrantedProfile -and !$PSBoundParameters.ContainsKey('Suite')) { $Suite = @('CoreTests', 'CorlibTests', 'AotTests', 'ILTests') }
if (!$OutputDirectory) {
    $reportName = if ($GrantedProfile) { 'results-granted' } else { 'results' }
    if ($MonoCompatibility) { $reportName += '-mono' }
    $OutputDirectory = Join-Path $cache $reportName
}
$revision = '71e023be66f17e98f649c5316903b861a5f852bd'
$archive = Join-Path $cache 'upstream.zip'
$source = Join-Path $cache "source/leanclr-$revision"
$null = New-Item -Type Directory -Force $cache,$OutputDirectory
if (!(Test-Path $archive)) {
    Invoke-WebRequest "https://codeload.github.com/focus-creative-games/leanclr/zip/$revision" -OutFile $archive
}
if ((Get-FileHash $archive).Hash -ne 'BA4F7CC7F5E7E2AEB0D1176CB02D51928FF4159268468AD59EDF880A08584F3B') {
    throw "Unexpected SHA256 for $archive"
}
if (!(Test-Path $source)) { Expand-Archive $archive (Join-Path $cache 'source') }
$refs = Join-Path $source 'src/libraries/mono-4.5'
$runner = Join-Path $cache "runners/$PID"
$buildOptions = @('-c', 'Release', '--nologo', '-v:q', '--artifacts-path', (Join-Path $runner 'sdk'), '-o', $runner)
if ($Version) { $buildOptions += "-p:Version=$Version" }
if ($ModPackageVersion) { $buildOptions += "-p:ModPackageVersion=$ModPackageVersion" }
if (!$PrepareOnly) {
    dotnet build $PSScriptRoot @buildOptions
    if ($LASTEXITCODE) { throw 'Building the conformance runner failed.' }
}
$failed = $false
foreach ($name in $Suite) {
    $destination = if ($Suite.Count -gt 1) { Join-Path $OutputDirectory $name } else { $OutputDirectory }
    if ($ReferenceDirectory) {
        $reference = if (Test-Path -LiteralPath (Join-Path $ReferenceDirectory "$name/summary.json")) { Join-Path $ReferenceDirectory $name } else { $ReferenceDirectory }
        if ([IO.Path]::GetFullPath($reference) -eq [IO.Path]::GetFullPath($destination)) { throw 'Use separate reference and output directories.' }
        $compiled = Join-Path $reference "assemblies/$name"
        if (!(Test-Path -LiteralPath (Join-Path $compiled "$name.dll"))) { throw "Missing original CLR input snapshot in $compiled." }
    } else {
        $compiled = [IO.Path]::GetFullPath((Join-Path $destination "assemblies/$name"))
        $target = Join-Path $source "src/tests/managed/$name/$name.csproj"
        $options = @('-nologo', '-v:q', '-p:Configuration=Debug', "-p:OutputPath=$compiled/", "-p:FrameworkPathOverride=$refs", '-p:BypassFrameworkInstallChecks=true')
        if ($name -eq 'ILTests') { $options += '-restore' }
        dotnet msbuild $target @options
        if ($LASTEXITCODE) { throw "Building LeanCLR $name failed." }
        Copy-Item -LiteralPath (Join-Path $source 'LICENSE') (Join-Path $compiled 'LeanCLR-LICENSE.txt')
    }
    if ($PrepareOnly) { continue }
    $arguments = @((Join-Path $compiled "$name.dll"), $destination)
    if ($ReferenceDirectory) { $arguments += @('--reference', $reference) }
    if ($Filter) { $arguments += @('--filter', $Filter) }
    if ($Strict) { $arguments += '--strict' }
    if ($ExtendedBudget) { $arguments += '--extended-budget' }
    if ($ExplicitGc) { $arguments += '--explicit-gc' }
    if ($SystemInformation) { $arguments += '--system-information' }
    if ($GrantedProfile) { $arguments += '--granted-profile' }
    if ($MonoCompatibility) { $arguments += '--mono-compatibility' }
    if ($WebFixtures) { $arguments += @('--web', $WebFixtures, (Join-Path $PSScriptRoot 'browser-cases.txt')) }
    dotnet (Join-Path $runner 'Conformance.dll') @arguments
    if ($LASTEXITCODE) { $failed = $true }
}
if ($PrepareOnly) { return }
if ($WebFixtures -and !$failed) { Copy-Item (Join-Path $source 'LICENSE') (Join-Path $WebFixtures 'LeanCLR-LICENSE.txt') }
if ($Suite.Count -gt 1) {
    $rows = foreach ($name in $Suite) {
        Get-Content -LiteralPath (Join-Path $OutputDirectory "$name/cases.jsonl") | ConvertFrom-Json
    }
    $unique = @($rows | Group-Object Source, Name)
    $statuses = foreach ($group in $unique) {
        $outcomes = @($group.Group.Status | Sort-Object -Unique)
        if ($outcomes.Count -eq 1) { $outcomes[0] } else { 'different-by-assembly' }
    }
    $counts = [ordered]@{}
    foreach ($status in ($statuses | Group-Object | Sort-Object Name)) { $counts[$status.Name] = $status.Count }
    $vmCounts = [ordered]@{}
    foreach ($group in $unique) {
        $states = @($group.Group | ForEach-Object {
            if ($_.Status -like 'upstream-*') { 'skipped' } elseif ($_.Vm) { 'failed' } else { 'passed' }
        } | Sort-Object -Unique)
        $state = if ($states.Count -eq 1) { $states[0] } else { 'different-by-assembly' }
        $vmCounts[$state] = 1 + [int]$vmCounts[$state]
    }
    $summary = [ordered]@{
        revision = $revision
        suites = $Suite
        grantedProfile = [bool]$GrantedProfile
        extendedBudget = [bool]($ExtendedBudget -or $GrantedProfile)
        explicitGc = [bool]($ExplicitGc -or $GrantedProfile)
        monoCompatibility = [bool]$MonoCompatibility
        systemInformation = [bool]($SystemInformation -or $GrantedProfile)
        executions = $rows.Count
        unique = $unique.Count
        outcomes = $counts
        vmOutcomes = $vmCounts
    }
    $summary | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'combined.json') -Encoding utf8
    Write-Host "$($unique.Count) unique source methods across $($rows.Count) suite entries. $(($counts.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ', ')."
}
if ($failed) { throw "Conformance check failed. See reports under $OutputDirectory." }
