param([Parameter(Mandatory)][string]$PublishedSite, [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$DefaultDirectory, [switch]$PrepareOnly)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
$site = (Get-Item -LiteralPath $PublishedSite).FullName
$out = (New-Item -ItemType Directory -Force $OutputDirectory).FullName
$tool = Join-Path $PSScriptRoot 'configured.mjs'
if (!$PrepareOnly) {
    node $tool preflight $site
    if ($LASTEXITCODE) { throw 'The published WASM site must include the external test entry.' }
}
if (!$DefaultDirectory) { $DefaultDirectory = Join-Path $repo 'artifacts/mod-conformance-fourth/browser-coreclr-contracts' }
$defaultReplay = (Get-Item -LiteralPath $DefaultDirectory).FullName
node (Join-Path $PSScriptRoot 'summarize.mjs') $defaultReplay --validate
if ($LASTEXITCODE) { throw 'Default 98-case journal or image identity mismatch.' }
$mode = if ($PrepareOnly) { 'plan' } else { 'prepare' }
foreach ($profile in 'default', 'upstream-contracts') {
    $groups = @('Smoke', 'GcContracts', 'ApiContracts')
    $folder = 'configured'
    if ($profile -eq 'default') {
        $groups += 'ApiVarargs'
        $folder = 'trusted-default'
    }
    $profileDirectory = Join-Path $out $folder
    node $tool $mode $site $defaultReplay $profileDirectory $profile
    if ($LASTEXITCODE) { throw "Could not stage pinned adapters for profile $profile." }
    if ($PrepareOnly) { continue }
    foreach ($group in $groups) {
        node (Join-Path $PSScriptRoot '../BrowserConformance/run.mjs') $site (Join-Path $profileDirectory $group) 24 1
        if ($LASTEXITCODE -notin 0,1) { throw "Browser worker failed for $group." }
    }
    node $tool report $site $defaultReplay $profileDirectory $profile
    if ($LASTEXITCODE) { throw "Observed unexpected $profile browser results." }
}
