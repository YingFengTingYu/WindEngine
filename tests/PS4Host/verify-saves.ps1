#requires -Version 7.3
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Logs)
$ErrorActionPreference = 'Stop'
$first = "$Logs/host-save/user"
$next = "$Logs/host-restore/user"
$directory = 'home/1000/savedata/WHST10001/WindManagedTest/userdata'
$saves = 'settings.json','slots/1.dat','slots/bg0.dat','slots/bg1.dat','slots/bg2.dat','slots/bg3.dat'
$records = foreach ($relative in @($saves | ForEach-Object { "$directory/$_" }) + 'data/PS4Host/cache/visit.txt') {
    $before = (Get-FileHash -Algorithm SHA256 -LiteralPath "$first/$relative").Hash
    $after = (Get-FileHash -Algorithm SHA256 -LiteralPath "$next/$relative").Hash
    if ($before -ne $after) { throw "Unexpected change after restarting the guest: $relative" }
    [ordered]@{ path = $relative; originalSha256 = $before.ToLowerInvariant(); restoredSha256 = $after.ToLowerInvariant() }
}
$records | ConvertTo-Json | Set-Content -LiteralPath "$Logs/host-restore/files.json" -Encoding utf8NoBOM
Write-Host "PASS $($records.Count) matching system save and cache files after restart"
