#Requires -Version 7.4
param(
    [string]$Runner,
    [string]$FrozenPackageManifest,
    [string]$OutputDirectory,
    [switch]$CompareLeanClr,
    [switch]$StagePlayer
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/../../..").Path
if (!$OutputDirectory) {
    $runtime = if ($FrozenPackageManifest) { 'frozen' } else { 'source' }
    $OutputDirectory = Join-Path $repo "artifacts/mod-tuple-layouts/semantics/$runtime"
}
if ($Runner -and $FrozenPackageManifest) { throw 'Choose either an existing runner or the frozen package manifest.' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdk = Join-Path $out 'sdk'
$oracle = Join-Path $PSScriptRoot '../CoreClrOracle'
$type = 'ValueTupleContracts'

dotnet build "$PSScriptRoot/$type.csproj" -c Release --artifacts-path $sdk --nologo -v:q
if ($LASTEXITCODE) { throw 'Building the ValueTuple guest failed.' }

$runnerProperties = @()
if ($FrozenPackageManifest) {
    $manifest = Get-Content -LiteralPath $FrozenPackageManifest -Raw | ConvertFrom-Json
    $packageDirectory = Join-Path $repo 'artifacts/packages'
    $backendHashes = @{}
    foreach ($package in $manifest.packages | Where-Object id -in 'WindEngine.Mod', 'WindEngine.Mod.DotNet') {
        $path = Join-Path $packageDirectory $package.file
        if ((Get-FileHash -LiteralPath $path).Hash -cne $package.sha256) {
            throw "Unexpected frozen package hash for $($package.id)."
        }
        $archive = [IO.Compression.ZipFile]::OpenRead($path)
        try {
            $stream = $archive.GetEntry("lib/net10.0/$($package.id).dll").Open()
            try { $backendHashes[$package.id] = (Get-FileHash -InputStream $stream).Hash }
            finally { $stream.Dispose() }
        }
        finally { $archive.Dispose() }
    }
    if ($backendHashes.Count -ne 2) { throw 'The manifest must include WindEngine.Mod and WindEngine.Mod.DotNet.' }
    $runnerProperties = @("-p:ModPackageVersion=$($manifest.version)", "-p:RestorePackagesPath=$out/nuget")
}
if (!$Runner) {
    dotnet build "$oracle/WindRunner.csproj" -c Release --artifacts-path $sdk --nologo -v:q @runnerProperties
    if ($LASTEXITCODE) { throw 'Building the Wind runner failed.' }
    $Runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
}
$runnerPath = (Resolve-Path -LiteralPath $Runner).Path
if ($FrozenPackageManifest) {
    foreach ($name in $backendHashes.Keys) {
        $loaded = Join-Path (Split-Path $runnerPath) "$name.dll"
        if ((Get-FileHash -LiteralPath $loaded).Hash -cne $backendHashes[$name]) {
            throw "The runner loaded $name from outside the frozen package."
        }
    }
}

$failures = [Collections.Generic.List[string]]::new()
$suites = @(foreach ($framework in 'net10.0', 'net11.0') {
    $guest = Join-Path $sdk "bin/$type/release_$framework/$type.dll"
    $selectors = @(dotnet $runnerPath --selectors $guest $type)
    if ($LASTEXITCODE -or !$selectors.Count) { throw "Could not find selectors in $guest." }
    $suite = @{ Name = "$type-$framework"; Guest = $guest; Type = $type; Framework = $framework; Selectors = $selectors }
    $parameters = @{
        Guest = $guest; GuestType = $type; Runner = $runnerPath; Cases = $selectors
        OutputDirectory = Join-Path $out $framework
        CompareLeanClr = $CompareLeanClr -and $framework -eq 'net10.0'
    }
    try {
        & "$oracle/compare-guest.ps1" @parameters | Write-Host
    }
    catch {
        $failures.Add($_.Exception.Message)
    }
    $suite
})

if ($StagePlayer) {
    & "$PSScriptRoot/../MemoryViews/stage-player.ps1" -Runner $runnerPath -Suites $suites -OutputDirectory (Join-Path $out 'player')
}
if ($failures.Count) { throw ($failures -join [Environment]::NewLine) }
