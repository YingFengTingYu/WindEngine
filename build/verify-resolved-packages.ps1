#requires -Version 7.2
param([Parameter(Mandatory)][string]$Assets)
$ErrorActionPreference = 'Stop'

# A nuspec minimum can resolve to a newer version. Check each actual target graph independently.
$pairs = Import-Csv -LiteralPath "$PSScriptRoot/../tests/PackageContracts/api/friends.tsv" -Delimiter "`t" -Header Owner, Friend
$lock = Get-Content -LiteralPath $Assets -Raw | ConvertFrom-Json -AsHashtable
if (!$lock.targets.Count) { throw "Expected a restored project.assets.json at $Assets." }
$checked = 0
foreach ($target in $lock.targets.GetEnumerator()) {
    $versions = @{}
    foreach ($item in $target.Value.GetEnumerator()) {
        if ($item.Value.type -ne 'package' -or $item.Key -notmatch '^WindEngine(?:\.|/)') { continue }
        $id, $version = $item.Key -split '/', 2
        $versions[$id] = $version
    }
    foreach ($pair in $pairs) {
        $owner = $versions[$pair.Owner]
        $friend = $versions[$pair.Friend]
        if (!$owner -or !$friend) { continue }
        if ($owner -ne $friend) {
            throw "Mixed WindEngine versions on $($target.Key): $($pair.Owner) $owner and $($pair.Friend) $friend have internal access. Upgrade them together."
        }
        $checked++
    }
}
Write-Output "PASS $checked resolved friend pairs in $Assets."
