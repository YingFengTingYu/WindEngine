param(
    [Parameter(Mandatory)][string]$BundleDirectory,
    [Parameter(Mandatory)][string]$PlayerDirectory,
    [Parameter(Mandatory)][string]$RewardGuestDirectory,
    [Parameter(Mandatory)][string]$DesktopComparison
)

$ErrorActionPreference = 'Stop'
$bundle = (Resolve-Path -LiteralPath $BundleDirectory).Path
$player = (Resolve-Path -LiteralPath $PlayerDirectory).Path
$reward = (Resolve-Path -LiteralPath $RewardGuestDirectory).Path
$reference = Get-Content -Raw -LiteralPath $DesktopComparison | ConvertFrom-Json
$manifestPath = Join-Path $bundle 'manifest.json'
$manifest = Get-Content -Raw -LiteralPath $manifestPath | ConvertFrom-Json -AsHashtable

function Stage($Source, $Relative) {
    $destination = Join-Path $bundle $Relative
    $null = [IO.Directory]::CreateDirectory((Split-Path $destination -Parent))
    Copy-Item -LiteralPath $Source -Destination $destination
    @{ file = $Relative; sha256 = (Get-FileHash -LiteralPath $destination).Hash }
}

$scripts = @(foreach ($file in 'bonus.lua','bonus-v2.lua','round.js','ungranted.js') {
    Stage "$player/mods/$file" "gameplay/$file"
})
$baseline = Stage "$player/mods/CSharpAwards/CSharpAwards.dll" 'gameplay/CSharpAwards.dll'
$mathNet = Stage "$player/mods/CSharpAwards/MathNet.Numerics.dll" 'gameplay/MathNet.Numerics.dll'
if ($mathNet.sha256 -ne $reference.privateDependencySha256) { throw 'Staged private dependency differs from the desktop game.' }
$guests = @{}
$replays = @(foreach ($replay in $reference.replays) {
    foreach ($target in $replay.initial,$replay.replacement) {
        if (!$guests.ContainsKey($target)) { $guests[$target] = Stage "$reward/$target/CSharpAwards.dll" "gameplay/$target/CSharpAwards.dll" }
    }
    if (!$replay.matched -or $guests[$replay.initial].sha256 -ne $replay.initialGuestSha256 -or
        $guests[$replay.replacement].sha256 -ne $replay.replacementGuestSha256) {
        throw 'Staged award guest differs from the passing desktop game.'
    }
    [ordered]@{ initial = $replay.initial; replacement = $replay.replacement; awardCalls = $replay.awardCalls }
})
$manifest.gameplay = [ordered]@{
    scripts = $scripts; original = $baseline; privateDependency = $mathNet; guests = $guests
    frames = $reference.frames; replays = $replays; desktopComparisonSha256 = (Get-FileHash -LiteralPath $DesktopComparison).Hash
}
$manifest | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $manifestPath
