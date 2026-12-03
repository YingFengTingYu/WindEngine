param([Parameter(Mandatory)][string]$ReportDirectory,
    [string]$OracleDirectory = (Join-Path $PSScriptRoot '../CoreClrOracle'))
$ErrorActionPreference = 'Stop'
$oracle = Get-Content (Join-Path $OracleDirectory 'upstream-baseline.json') -Raw | ConvertFrom-Json -AsHashtable
$summary = Get-Content (Join-Path $ReportDirectory 'aggregate.json') -Raw | ConvertFrom-Json -AsHashtable
if ($summary.leanClrRevision -ne $oracle.revision) { throw 'The two runs use different LeanCLR revisions.' }
if ($summary.guestSha256.Count -ne $oracle.fixtureDlls.Count -or $summary.dependencySha256.Count -ne $oracle.nkgDlls.Count) {
    throw 'The two runs include different guest or workload assemblies.'
}
foreach ($suite in $summary.guestSha256.Keys) {
    if ($summary.guestSha256[$suite] -ne $oracle.fixtureDlls["ManagedNet10.$suite"]) { throw "Different guest bytes for $suite" }
}
foreach ($dll in $summary.dependencySha256.Keys) {
    if ($summary.dependencySha256[$dll] -ne $oracle.nkgDlls[$dll]) { throw "Different workload bytes for $dll" }
}
$wind = @{}
foreach ($row in Get-Content (Join-Path $ReportDirectory 'cases.jsonl') | ConvertFrom-Json) {
    $wind.Add(($row.type + '::' + $row.method), $row)
}
$reference = @(Import-Csv (Join-Path $OracleDirectory 'upstream-results.tsv') -Delimiter ([char]9))
$rows = @(foreach ($entry in $reference) {
    $id = $entry.type + '::' + $entry.method
    if (!$wind.ContainsKey($id)) { throw "Missing or duplicate comparison entry $id" }
    $tested = $wind[$id]
    if ($tested.suite -ne $entry.suite -or $tested.excluded) { throw "Missing or mismatched suite input for $id" }
    $wind.Remove($id)
    [pscustomobject]@{ id=$id; leanclr=$entry.status; wind=if ($tested.vm) {'fail'} else {'pass'};
        desktopComparison=$tested.outcome; firstWindFailure=$tested.vm }
})
if ($wind.Count -ne 0) { throw "Unexpected Wind entries: $($wind.Keys -join ', ')" }
$rows | Export-Csv (Join-Path $ReportDirectory 'leanclr-comparison.tsv') -NoTypeInformation -Delimiter ([char]9) -Encoding utf8
$counts = [ordered]@{}
foreach ($group in $rows | Group-Object leanclr) {
    $counts[$group.Name] = [ordered]@{
        windPass = @($group.Group | Where-Object wind -eq 'pass').Count
        windFail = @($group.Group | Where-Object wind -eq 'fail').Count
    }
}
$comparison = [ordered]@{
    revision = $oracle.revision; matchedGuestImages = $oracle.fixtureDlls.Count; matchedWorkloadImages = $oracle.nkgDlls.Count
    entries = $rows.Count; upstreamExecuted = $counts.pass.windPass + $counts.pass.windFail +
        $counts.'guest-failed'.windPass + $counts.'guest-failed'.windFail
    resultsByUpstreamStatus = $counts
    remainingWindFailures = @($rows | Where-Object wind -eq 'fail' | Select-Object id,leanclr,firstWindFailure)
}
$comparison | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $ReportDirectory 'oracle-comparison.json') -Encoding utf8
if ($counts.pass.windFail -ne 0) { throw "$($counts.pass.windFail) upstream successes failed in Wind." }
Write-Host "$($counts.pass.windPass)/$($oracle.outcomes.pass) upstream successes also passed Wind. Compared $($rows.Count) entries."
