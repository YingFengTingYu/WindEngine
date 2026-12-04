function Read-CoinGameReplay([string[]] $Lines, [ValidateSet('net10.0', 'net11.0')] [string] $InitialGuest,
    [switch] $CheckRejectedReloads, [switch] $CheckJavaScriptReload) {
    $first, $next = if ($InitialGuest -eq 'net10.0') { 34, 37 } else { 37, 34 }
    $awards = [ordered]@{ 'Idle' = 0; 'Base game' = 11; '+ Lua' = 14; '+ JavaScript' = 28; '+ C# DLL' = $first }
    if ($CheckRejectedReloads) {
        $awards += [ordered]@{ 'Missing module' = $first; 'Stale module' = $first; 'Failed entry' = 28 }
    }
    $awards['Reload C# DLL'] = $next
    if ($CheckJavaScriptReload) {
        $awards += [ordered]@{ 'Reload JavaScript' = $next + 14; 'Reload Lua' = $next + 17; 'Unload JavaScript' = 15 }
    } else {
        $awards += [ordered]@{ 'Reload Lua' = $next + 2; 'Unload JavaScript' = $next - 13 }
    }
    $awards += [ordered]@{ 'Unload C# DLL' = 15; 'Unload Lua' = 11; 'Deny ungranted API' = 11; 'Resume base game' = 11 }
    $withCheckpoint = '+ C# DLL', 'Missing module', 'Stale module', 'Failed entry', 'Reload C# DLL', 'Reload JavaScript', 'Reload Lua', 'Unload JavaScript'
    $total = 0
    $balance = [bigint]::Zero
    $unit = ([bigint]::One -shl 136) + 1
    $expected = @(foreach ($stage in $awards.Keys) {
        $award = $awards[$stage]
        # A denied pickup leaves the last award on screen and does not change the total.
        if ($stage -ne 'Deny ungranted API') { $total += $award }
        "$stage award=$award total=$total bar=${award}px"
        if ($stage -in $withCheckpoint) {
            $balance = 2 * $balance + $award * $unit
            $bytes = [Convert]::ToHexString($balance.ToByteArray($true, $true))
            "Wide score $stage total=$($balance.ToString([Globalization.CultureInfo]::InvariantCulture)) save=$bytes"
        }
    })
    $expected += 'PASS WindEngine player Mod game loop'
    $normalized = @($Lines -creplace ' +award= *', ' award=' -creplace ' total= *', ' total=' -creplace ' bar= *', ' bar=')
    [ordered]@{
        matched = [Linq.Enumerable]::SequenceEqual([string[]]$normalized, [string[]]$expected)
        frames = @($Lines -cmatch 'award= *\d+ total= *\d+ bar= *\d+px$')
        wideScores = @($Lines -cmatch '^Wide score .+ total=\d+ save=[0-9A-F]+$')
        firstAward = $first
        replacementAward = $next
        finalTotal = $total
    }
}
