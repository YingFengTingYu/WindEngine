#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string]$PlayerDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$ChromePath = (Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'Google/Chrome/Application/chrome.exe'),
    [string]$EdgePath = (Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft/Edge/Application/msedge.exe')
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$site = Join-Path $PlayerDirectory 'site'
$bundle = Join-Path $site 'LinkedGameplay/bundle'
$published = Get-Content -LiteralPath (Join-Path $PlayerDirectory 'publish.json') -Raw | ConvertFrom-Json
$wasmSha256 = (Get-FileHash -LiteralPath (Join-Path $site 'runtime/wasm/bootsharp.wasm')).Hash
$manifestSha256 = (Get-FileHash -LiteralPath (Join-Path $bundle 'manifest.json')).Hash
$bundleManifest = Get-Content -Raw -LiteralPath (Join-Path $bundle 'manifest.json') | ConvertFrom-Json
if ($published.compiler -cne 'NativeAOT-LLVM' -or $published.wasmSha256 -cne $wasmSha256 -or
    $published.bundleManifestSha256 -cne $manifestSha256 -or
    ($bundleManifest.linkedGameplay.windowsSdkManifestSha256 -and
        $published.sdkManifestSha256 -cne $bundleManifest.linkedGameplay.windowsSdkManifestSha256)) {
    throw 'The browser player or bundle differs from the NativeAOT publish receipt.'
}

$runner = Join-Path $PSScriptRoot '../RuntimeOperations/run.mjs'
$browsers = [ordered]@{
    'Google Chrome' = $ChromePath
    'Microsoft Edge' = $EdgePath
}
$previousBrowser = $env:WIND_BROWSER_BINARY
try {
    $completed = [ordered]@{}
    foreach ($browser in $browsers.Keys) {
        $env:WIND_BROWSER_BINARY = $browsers[$browser]
        if (!(Test-Path -LiteralPath $env:WIND_BROWSER_BINARY)) { throw "Browser $browser is missing." }
        $out = Join-Path $OutputDirectory $browser
        node $runner $site $bundle $out $published.version
        if ($LASTEXITCODE) { throw "$browser comparison failed. See $out/comparison.json." }
        $result = Get-Content -LiteralPath (Join-Path $out 'comparison.json') -Raw | ConvertFrom-Json
        if (!$result.linkedGameMatched -or $result.package.sha256 -cne $published.dotNetPackageSha256 -or
            $result.wasmSha256 -cne $wasmSha256 -or $result.browserBrands.brand -cnotcontains $browser) {
            throw "$browser did not verify the requested player."
        }
        foreach ($probe in 'hookCapabilities', 'guestCapabilities') {
            if ($bundleManifest.$probe -and !$result.$probe.matched) {
                throw "$browser did not pass $probe. See $out/comparison.json."
            }
        }
        $replays = @($result.linkedGameplay.replays | Where-Object { !$_.recovery })
        $recovery = @($result.linkedGameplay.replays | Where-Object recovery)
        if ($bundleManifest.linkedGameplay.windowsSdkManifestSha256) {
            $frames, $saves, $total = if ($bundleManifest.linkedGameplay.javascriptReplacement) { 16, 8, 377 } else { 15, 7, 320 }
            foreach ($framework in 'net10.0', 'net11.0') {
                $run = @($recovery | Where-Object initial -CEQ $framework)
                if ($run.Count -ne 1 -or !$run[0].matched -or $run[0].observations.Count -ne $frames -or
                    $run[0].wideScores.Count -ne $saves -or $run[0].observations[-1].total -ne $total) {
                    throw "$browser did not complete the $framework failed-reload replay."
                }
            }
        }
        $completed[$browser] = [ordered]@{
            result = "$browser/comparison.json"
            browserVersion = ($result.browserBrands | Where-Object brand -CEQ $browser).version
            tupleCases = $bundleManifest.tupleCaseCount ?? $result.passes
            additionalCases = $result.passes - ($bundleManifest.tupleCaseCount ?? $result.passes)
            awardTupleStride = $result.linkedGameplay.layout.awardStride
            frames = @($replays | ForEach-Object { $_.observations.Count })
            totalScores = @($replays | ForEach-Object { $_.observations[-1].total })
            wideTotalScores = @($replays | ForEach-Object { $_.wideScores[-1].total })
        }
        if ($recovery.Count) {
            $completed[$browser].recovery = @($recovery | ForEach-Object {
                [ordered]@{ initial = $_.initial; frames = $_.observations.Count; checkpoints = $_.wideScores.Count
                    finalTotal = $_.observations[-1].total; canvas = $_.canvasFile }
            })
        }
        foreach ($probe in 'hookCapabilities', 'guestCapabilities') {
            if ($bundleManifest.$probe) { $completed[$browser][$probe] = $result.$probe }
        }
    }
    [ordered]@{
        version = $published.version; sdkManifestSha256 = $published.sdkManifestSha256
        packages = $published.packages; wasmSha256 = $wasmSha256; bundleManifestSha256 = $manifestSha256
        browsers = $completed
    } | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'results.json') -Encoding utf8
} finally {
    $env:WIND_BROWSER_BINARY = $previousBrowser
}
