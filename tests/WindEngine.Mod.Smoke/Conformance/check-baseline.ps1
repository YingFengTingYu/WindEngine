param(
    [Parameter(Mandatory)][string]$DefaultDirectory,
    [Parameter(Mandatory)][string]$GrantedDirectory,
    [string]$MonoDirectory
)

$ErrorActionPreference = 'Stop'
$baseline = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'baseline.json') -Raw | ConvertFrom-Json -AsHashtable
$issues = [Collections.Generic.List[string]]::new()

foreach ($suite in $baseline.suites.Keys) {
    $referenceHashes = $null
    $directories = [ordered]@{ default = $DefaultDirectory; granted = $GrantedDirectory }
    if ($MonoDirectory) { $directories.mono = $MonoDirectory }
    foreach ($mode in $directories.Keys) {
        $root = $directories[$mode]
        $directory = Join-Path $root $suite
        $summary = Get-Content -LiteralPath (Join-Path $directory 'summary.json') -Raw | ConvertFrom-Json
        if ($summary.revision -ne $baseline.revision -or $summary.host -ne $baseline.host -or
            $summary.suite -ne $suite -or $summary.filter -or
            $summary.grantedProfile -ne ($mode -ne 'default') -or
            [bool]$summary.monoCompatibility -ne ($mode -eq 'mono')) {
            throw "Report metadata does not match the $mode $suite baseline: $directory"
        }
        $hashes = @($summary.upstreamSha256.psobject.Properties | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join "`n"
        if ($mode -eq 'default') { $referenceHashes = $hashes }
        elseif ($referenceHashes -cne $hashes) { throw "The two profiles used different input DLLs for $suite." }

        $ids = [Collections.Generic.List[string]]::new()
        foreach ($row in (Get-Content -LiteralPath (Join-Path $directory 'cases.jsonl') | ConvertFrom-Json)) {
            $ids.Add("$($row.Source)|$($row.Name)")
            $accepted = switch ($row.Status) {
                'passed' { $true }
                'reference-failed' { $baseline.referenceFailed -ccontains $row.Name }
                'upstream-ignore' { $baseline.upstreamIgnored -ccontains $row.Name }
                'profile-denied' { $mode -eq 'default' -and $baseline.defaultDenied -ccontains $row.Name }
                'execution-limit' { $mode -eq 'default' -and $baseline.defaultBudget -ccontains $row.Name }
                default { $false }
            }
            if (!$accepted) { $issues.Add("$mode $suite $($row.Status) $($row.Name)") }
            if ($mode -eq 'mono' -and $row.Vm -and $baseline.monoVmFailures -cnotcontains $row.Name) {
                $issues.Add("$mode $suite VM failed $($row.Name)")
            }
        }
        $ids.Sort([StringComparer]::Ordinal)
        $bytes = [Text.Encoding]::UTF8.GetBytes(($ids -join "`n"))
        $manifest = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
        if ($manifest -ne $baseline.suites[$suite]) { $issues.Add("$mode $suite has a different set of source methods") }
    }
}
if ($issues.Count) { throw ("LeanCLR conformance regressions:`n" + ($issues -join "`n")) }
Write-Output 'The selected profiles match the pinned method lists and known outcomes.'
