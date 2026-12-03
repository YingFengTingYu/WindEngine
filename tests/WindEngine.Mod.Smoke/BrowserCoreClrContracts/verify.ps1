param([string]$ContractsDirectory, [string]$PublishedSite, [string]$OutputDirectory,
    [ValidateRange(1,128)][int]$BatchSize = 24, [switch]$PrepareOnly, [switch]$Check,
    [switch]$CompareProfiles, [string]$FrozenDirectory, [switch]$ProfileGate, [string]$DefaultDirectory)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if ($ProfileGate) {
    if (!$PublishedSite) { $PublishedSite = Join-Path $PSScriptRoot '../Web/bin/Release/site' }
    if (!$OutputDirectory) {
        $wasm = (Get-FileHash -Algorithm SHA256 (Join-Path $PublishedSite 'runtime/wasm/bootsharp.wasm')).Hash
        $OutputDirectory = Join-Path $repo "artifacts/browser-coreclr-profiles/$wasm"
    }
    & (Join-Path $PSScriptRoot 'verify-configured.ps1') -PublishedSite $PublishedSite -OutputDirectory $OutputDirectory -DefaultDirectory $DefaultDirectory -PrepareOnly:$PrepareOnly
    return
}
if (!$ContractsDirectory) { $ContractsDirectory = Join-Path $repo 'artifacts/coreclr-contracts' }
if (!$PublishedSite) { $PublishedSite = Join-Path $repo 'artifacts/mod-conformance-fourth/browser-coretests-site' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-conformance-fourth/browser-coreclr-contracts' }
$directory = (New-Item -ItemType Directory -Force $OutputDirectory).FullName
$selection = Join-Path $directory 'entries.tsv'
$entries = @(python (Join-Path $PSScriptRoot '../CoreClrOracle/entry-scope.py') --list)
if ($LASTEXITCODE) { throw 'Pinned upstream selector failed.' }
[IO.File]::WriteAllLines($selection, [string[]]$entries)
dotnet run -c Release --project (Join-Path $PSScriptRoot 'Prepare') -- $selection $ContractsDirectory $PublishedSite $directory
if ($LASTEXITCODE) { throw 'Preparing original DLLs and test adapters failed.' }
if ($PrepareOnly) { return }
foreach ($group in 'Smoke', 'GcContracts', 'ApiContracts', 'ApiVarargs') {
    $caseDirectory = Join-Path $directory $group
    node (Join-Path $PSScriptRoot '../BrowserConformance/run.mjs') $PublishedSite $caseDirectory $BatchSize 1
    $workerExit = $LASTEXITCODE
    $summary = Get-Content -Raw (Join-Path $caseDirectory 'summary.json') | ConvertFrom-Json
    if ($summary.completed -ne $summary.count -or ($workerExit -ne 0 -and $workerExit -ne 1)) {
        throw "Incomplete Chromium run for $group; inspect its journal."
    }
}
$options = @($directory)
if ($Check) { $options += '--check' }
node (Join-Path $PSScriptRoot 'summarize.mjs') @options
if ($LASTEXITCODE) { throw 'Browser replay summary failed validation.' }
if ($CompareProfiles) {
    if (!$FrozenDirectory) { $FrozenDirectory = Join-Path $repo 'artifacts/mod-conformance-fourth/modern-runner' }
    $frozen = (Get-Item -LiteralPath $FrozenDirectory).FullName
    dotnet run -c Release --project (Join-Path $PSScriptRoot 'ProfileProbe') "-p:FrozenDirectory=$frozen" -- $directory
    if ($LASTEXITCODE) { throw 'Managed single-setting comparison failed.' }
}
