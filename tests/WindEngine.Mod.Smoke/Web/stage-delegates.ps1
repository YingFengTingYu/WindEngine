param(
    [Parameter(Mandatory)] [string] $NativeX64Evidence,
    [Parameter(Mandatory)] [string] $FrameworkMapDirectory,
    [Parameter(Mandatory)] [string] $Destination
)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
$results = Get-Content -Raw -LiteralPath (Join-Path $NativeX64Evidence 'comparison.json') | ConvertFrom-Json
$map = $results.frameworkMap
if ($results.architecture -ne 'x64' -or !$results.package.version -or !$map.matched -or
    $map.caseCount -ne 20 -or $map.lineCount -ne 250 -or $results.frames.Count -ne 11 -or
    $results.replays.Count -ne 2 -or ($results.replays | Where-Object { !$_.matched })) {
    throw 'The browser replay requires a passing packaged x64 player comparison for both delegate guests and the CLR reference.'
}
$package = Join-Path $repo "artifacts/packages/WindEngine.Mod.DotNet.$($results.package.version).nupkg"
if ((Get-FileHash -LiteralPath $package).Hash -cne $results.package.sha256) {
    throw 'The Mod backend package differs from the x64 replay package.'
}

$files = [ordered]@{}
function Copy-Verified([string]$Source, [string]$RelativeTarget, [string]$Hash) {
    if (!$Hash -or (Get-FileHash -LiteralPath $Source).Hash -cne $Hash) {
        throw "The replay input differs from the x64 evidence: $Source"
    }
    $target = Join-Path $Destination $RelativeTarget
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent $target))
    Copy-Item -LiteralPath $Source -Destination $target -Force
    $files.Add($RelativeTarget, $Hash)
}

Copy-Verified (Join-Path $FrameworkMapDirectory 'Adapter.dll') 'Adapter.dll' $map.adapterSha256
Copy-Verified (Join-Path $FrameworkMapDirectory 'FrameworkMap.dll') 'FrameworkMap.dll' $map.guestSha256
Copy-Verified (Join-Path $FrameworkMapDirectory 'expected.txt') 'expected.txt' $map.expectedSha256

foreach ($framework in 'net10.0', 'net11.0') {
    $initial = $results.replays | Where-Object initial -eq $framework
    $replacement = $results.replays | Where-Object replacement -eq $framework
    if (!$initial.initialGuestSha256 -or $initial.initialGuestSha256 -cne $replacement.replacementGuestSha256) {
        throw "The recorded $framework guest differs between x64 replacement orders."
    }
    $file = "$framework-to-$($initial.replacement)/mods/CSharpAwards/CSharpAwards.dll"
    Copy-Verified (Join-Path $NativeX64Evidence $file) "$framework/CSharpAwards.dll" $initial.initialGuestSha256
}

[ordered]@{
    package = $results.package
    nativeX64PlayerSha256 = $results.playerSha256
    privateDependencySha256 = $results.privateDependencySha256
    frameworkCaseCount = $map.caseCount
    frameworkObservationCount = $map.lineCount - $map.caseCount
    frames = $results.frames
    replays = $results.replays | Select-Object initial, replacement, awardCalls
    files = $files
} | ConvertTo-Json -Depth 6 | Set-Content -Encoding utf8 -LiteralPath (Join-Path $Destination 'manifest.json')
