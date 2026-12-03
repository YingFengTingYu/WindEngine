param([Parameter(Mandatory)][string]$WindDirectory, [Parameter(Mandatory)][string]$OracleDirectory, [switch]$Check)
$ErrorActionPreference = 'Stop'
$actual = Get-Content -LiteralPath (Join-Path $WindDirectory 'wind-summary.json') -Raw | ConvertFrom-Json -AsHashtable
$original = Get-Content -LiteralPath (Join-Path $OracleDirectory 'wind-summary.json') -Raw | ConvertFrom-Json -AsHashtable
foreach ($file in 'ManagedNet10.LegacyTests.dll', 'ILTests.Native.dll') {
    if (!$actual.hashes[$file] -or $actual.hashes[$file] -ne $original.hashes[$file]) { throw "Different guest bytes for $file." }
}
$oracle = Get-Content -LiteralPath (Join-Path $OracleDirectory 'leanclr.json') -Raw | ConvertFrom-Json
$rows = @(Get-Content -LiteralPath (Join-Path $WindDirectory 'wind.jsonl') | ConvertFrom-Json)
$byName = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
foreach ($entry in $oracle.entries) { $byName.Add($entry.entry, $entry) }
$seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$result = foreach ($row in $rows) {
    if (!$seen.Add($row.method) -or !$byName.ContainsKey($row.method)) { throw "Different group manifest at $($row.method)." }
    $reference = $byName[$row.method]
    [pscustomobject]@{ method = $row.method; wind = if ($row.failure) { 'fail' } else { 'pass' }
        leanclr = if ($reference.leanclr.exit_code -eq 0) { 'pass' } else { 'fail' }; windError = $row.failure }
}
if ($seen.Count -ne 459 -or $byName.Count -ne $seen.Count) { throw 'Expected the complete pinned 459-group inventory.' }
$report = [ordered]@{ revision = '9a8ce810b75da72cc0c0e55c2c21480f9287c64c'; hashes = $actual.hashes
    groups = $seen.Count; windPass = @($result | Where-Object wind -eq pass).Count
    leanClrPass = @($result | Where-Object leanclr -eq pass).Count
    bothPass = @($result | Where-Object { $_.wind -eq 'pass' -and $_.leanclr -eq 'pass' }).Count
    leanClrOnly = @($result | Where-Object { $_.wind -eq 'fail' -and $_.leanclr -eq 'pass' } | ForEach-Object method)
    windOnly = @($result | Where-Object { $_.wind -eq 'pass' -and $_.leanclr -eq 'fail' } | ForEach-Object method)
    bothFail = @($result | Where-Object { $_.wind -eq 'fail' -and $_.leanclr -eq 'fail' } | ForEach-Object method) }
$report | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $WindDirectory 'comparison.json') -Encoding utf8
Write-Output "Wind $($report.windPass), original leanrun $($report.leanClrPass), both $($report.bothPass), total $($report.groups)."
if ($Check) {
    $baseline = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'legacy-baseline.json') -Raw | ConvertFrom-Json
    foreach ($name in 'leanClrOnly', 'windOnly', 'bothFail') {
        $difference = Compare-Object -ReferenceObject @($baseline.$name) -DifferenceObject @($report.$name)
        if ($difference) { throw "Different $name outcomes: $(($difference | ForEach-Object InputObject) -join ', ')" }
    }
}
