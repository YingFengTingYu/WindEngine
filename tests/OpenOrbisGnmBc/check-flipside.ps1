#requires -Version 7.6
# Optional integration check. Run with pwsh on .NET 10+ to read the local WindEngine assembly.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Game,
    [Parameter(Mandatory)][ValidateSet('rgba8888','bc3','bc7')][string]$Encoding
)
$ErrorActionPreference = 'Stop'
$Game = (Resolve-Path -LiteralPath $Game).Path
$run = Get-Content -LiteralPath "$Game/run/result.json" -Raw | ConvertFrom-Json
$guest = Get-Content -LiteralPath "$Game/run/guest.log" -Raw
$app = "$Game/app"
$temp = "$Game/run/user/temp"
if ($run.packageSha256) {
    if ((Get-FileHash -LiteralPath "$app/Flipside.PS4.Homebrew.pkg").Hash -ne $run.packageSha256) { throw 'Wrong replay package.' }
    $app = "$Game/run/package/uroot"
    $titleId = (Get-Content -LiteralPath "$Game/package.json" -Raw | ConvertFrom-Json).titleId
    if ($titleId -cnotmatch '^[A-Z]{4}[0-9]{5}$') { throw 'Invalid replay title ID.' }
    $temp = Join-Path $temp $titleId
}
$sha = (Get-FileHash -LiteralPath "$app/eboot.bin").Hash.ToLowerInvariant()
if (!$run.passed -or !$run.readback -or $run.guestExitCode -ne 0 -or $run.imageSha256 -cne $sha -or
    !(Select-String -LiteralPath "$Game/audit.log" -SimpleMatch 'PASS OpenOrbis ELF, SELF and static Jaguar ISA checks') -or
    $guest -notmatch 'finish=2660 winner=0 score=1331 checksum=239D3D68' -or
    $guest -notmatch 'PASS returned to title' -or
    $guest -notmatch 'effects gpu=True panes=[1-9]\d* glow=[1-9]\d* lighten=[1-9]\d* fallback=0\b') {
    throw 'Expected the full Flipside PS4 game replay with GNM effects.'
}
$effects = $Matches[0]
$frames = Get-Content -LiteralPath "$Game/frames.json" -Raw | ConvertFrom-Json
$ready = [regex]::Matches($guest, '\[PS4\] ready (\d+)x(\d+)\b')
if ($ready.Count -ne 1 -or $ready[0].Value -cnotin '[PS4] ready 1280x720','[PS4] ready 1920x1080') {
    throw 'Expected one supported PS4 output size in the guest log.'
}
$width = [int]$ready[0].Groups[1].Value
$height = [int]$ready[0].Groups[2].Value
$pixels = $width * $height
foreach ($name in 'title','race') {
    $frame = $frames.$name
    $captures = [regex]::Matches($guest, "\[PS4\] captured $name pixels=(\d+)\b")
    if ($captures.Count -ne 1 -or [int]$captures[0].Groups[1].Value -ne $pixels -or
        $frame.width -ne $width -or $frame.height -ne $height -or $frame.format -cne 'RGBA8') {
        throw "Unexpected $name frame metadata for ${width}x$height."
    }
    $raw = Get-Item -LiteralPath "$temp/flipside-$name.rgba"
    if ($raw.Length -ne $pixels * 4 -or (Get-FileHash -LiteralPath $raw.FullName).Hash -ne $frame.sha256 -or
        $frame.sampledColors -lt 32) { throw "Invalid $name readback." }
}
if ($frames.title.sha256 -eq $frames.race.sha256) { throw 'Unexpected identical readbacks.' }

$project = Get-Content -LiteralPath "$Game/build/obj/Flipside.PS4.Homebrew/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
$gnm = @($project.libraries.Keys | Where-Object { $_ -cmatch '^WindEngine\.Graphics\.Gnm/' })
if ($gnm.Count -ne 1) { throw 'Missing or ambiguous GNM package.' }
[void][Reflection.Assembly]::LoadFrom("$Game/build/bin/Flipside.PS4.Homebrew/release/WindEngine.dll")
$catalogPath = "$app/wind-assets/Flipside.catalog"
$inputFile = [IO.File]::OpenRead($catalogPath)
try { $catalog = [WindEngine.Assets.Catalog.AssetMetadata]::ReadCatalog($inputFile) }
finally { $inputFile.Dispose() }

$pages = @($catalog.Resources | Where-Object Texture)
if ($pages.Count -ne 12) { throw "Expected 12 atlas pages in the Flipside replay fixture, got $($pages.Count)." }
$pageBytes = if ($Encoding -eq 'rgba8888') { 16MB } else { 4MB }
foreach ($page in $pages) {
    $m = $page.Texture.Mips[0]
    if ($page.Texture.Encoding -cne $Encoding -or $m.Width -ne 2048 -or $m.Height -ne 2048 -or
        $page.Texture.Mips.Count -ne 1 -or $m.Length -ne $pageBytes) {
        throw "Unexpected atlas layout: $($page.Id)"
    }
}

# Compare size classes in shadPS4's direct-memory log, not process-wide peak usage.
$allocations = Select-String -LiteralPath "$Game/run/user/log/shad_log.txt" -Pattern 'sceKernelAllocateDirectMemory:.*len = (0x[0-9a-f]+), alignment = 0x4000, memoryType = 0x3,'
$counts = [ordered]@{ fourMiB = 0; sixteenMiB = 0 }
foreach ($row in $allocations) {
    switch ($row.Matches[0].Groups[1].Value) {
        '0x400000' { $counts.fourMiB++ }
        '0x1000000' { $counts.sixteenMiB++ }
    }
}
if (($Encoding -eq 'rgba8888' -and !$counts.sixteenMiB) -or
    ($Encoding -ne 'rgba8888' -and (!$counts.fourMiB -or $counts.sixteenMiB))) {
    throw 'Unexpected direct-memory allocation sizes for this fixture.'
}
[ordered]@{
    package = $gnm[0]
    encoding = $Encoding
    catalogSha256 = (Get-FileHash -LiteralPath $catalogPath).Hash.ToLowerInvariant()
    pages = $pages.Count
    baseLevelBytes = [long]($pages | ForEach-Object { $_.Texture.Mips[0].Length } | Measure-Object -Sum).Sum
    directAllocationCalls = $counts
    emulator = $run.emulator
    emulatorCommit = $run.commit
    imageSha256 = $sha
    guestExitCode = $run.guestExitCode
    hostExitHex = $run.hostExitHex
    effects = $effects
    race = [regex]::Match($guest, 'finish=\d+ winner=\d+ score=\d+ checksum=[0-9A-F]+').Value
    frames = $frames
    hardwareVerified = $false
} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath "$Game/atlas-check.json" -Encoding utf8NoBOM
Write-Host "Flipside $Encoding passed. See $Game/atlas-check.json"
