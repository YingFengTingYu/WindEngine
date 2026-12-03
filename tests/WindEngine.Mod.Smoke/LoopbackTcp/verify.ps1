param(
    [string]$OutputDirectory,
    [string]$NkgFixtureRoot,
    [string]$FrozenRunner,
    [string]$ModPackageVersion,
    [switch]$PublishNative
)

$ErrorActionPreference = 'Stop'
if ($FrozenRunner -and !$NkgFixtureRoot) { throw 'Provide -NkgFixtureRoot with -FrozenRunner.' }
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/loopback-tcp' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$guests = Join-Path $out 'guests'
$managed = Join-Path $out 'managed'
$native = Join-Path $out 'win-x64'
$project = Join-Path $PSScriptRoot 'LoopbackTcp.csproj'
$guestProject = Join-Path $PSScriptRoot 'Guest/LoopbackGuest.csproj'
$failedEntryProject = Join-Path $PSScriptRoot 'Guest/FailedEntry/FailedEntry.csproj'
$properties = @()
if ($ModPackageVersion) { $properties += "-p:ModPackageVersion=$ModPackageVersion" }

function Invoke-DotNet {
    & dotnet @args
    if ($LASTEXITCODE) { throw "dotnet $args failed with exit code $LASTEXITCODE." }
}

foreach ($framework in @('net10.0', 'net11.0')) {
    Invoke-DotNet build $guestProject -c Release -f $framework -o (Join-Path $guests $framework) @properties
}
Invoke-DotNet build $failedEntryProject -c Release -o $guests @properties
Invoke-DotNet build $project -c Release -o $managed @properties
if ($PublishNative) {
    Invoke-DotNet publish $project -c Release -r win-x64 '-p:PublishAot=true' -o $native @properties
}

$nkg = $null
if ($NkgFixtureRoot) {
    $NkgFixtureRoot = (Get-Item -LiteralPath $NkgFixtureRoot).FullName
    $nkg = [IO.Directory]::CreateDirectory((Join-Path $out 'nkg')).FullName
    $guest = Join-Path $NkgFixtureRoot 'NkgSmoke/ManagedNet10.NkgSmoke.dll'
    $baseline = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../CoreClrOracle/upstream-baseline.json') -Raw | ConvertFrom-Json -AsHashtable
    $hashes = $baseline.nkgDlls
    if ($hashes.Count -ne 8) { throw 'Expected eight pinned NKG dependencies.' }
    if ((Get-FileHash -LiteralPath $guest).Hash -cne $baseline.fixtureDlls.'ManagedNet10.NkgSmoke') {
        throw 'The original NKG guest hash differs from the pinned baseline.'
    }
    Copy-Item -LiteralPath $guest -Destination $nkg
    $dependencies = foreach ($file in $hashes.Keys) {
        $source = Join-Path $NkgFixtureRoot "NkgDependencies/$file"
        if ((Get-FileHash -LiteralPath $source).Hash -cne $hashes[$file]) { throw "Unexpected NKG library hash for $file." }
        Copy-Item -LiteralPath $source -Destination $nkg
        Join-Path $nkg $file
    }

    $entryType = 'ManagedNet10.NkgSmoke.Program'
    $entryMethod = 'RunHostingWebDebugStartSmoke'
    if ($FrozenRunner) {
        $frozenLog = Join-Path $out 'frozen-nkg.log'
        & dotnet $FrozenRunner $guest $entryType $entryMethod 'gc-extended' @dependencies 2>&1 |
            Set-Content -LiteralPath $frozenLog
        if ($LASTEXITCODE -eq 0 -or !(Select-String -LiteralPath $frozenLog -SimpleMatch "Cannot construct 'System.Net.Sockets.TcpListener'." -Quiet)) {
            throw "The frozen runner did not reproduce the original NKG listener failure. See $frozenLog."
        }
        Write-Output 'The frozen runner reproduced the NKG TCP listener failure.'
    }

    $adapter = Join-Path $nkg 'Adapter.dll'
    $windRunner = Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj'
    Invoke-DotNet run -c Release --project $windRunner @properties -- --emit-adapter $guest $entryType $entryMethod $adapter
    $healthProject = Join-Path $PSScriptRoot 'Guest/NkgHealth/NkgHealthGuest.csproj'
    Invoke-DotNet build $healthProject -c Release -o $nkg "-p:NkgFixtureRoot=$NkgFixtureRoot" @properties
}

$failures = [Collections.Generic.List[string]]::new()
function Invoke-Fixture([string]$label, [string]$runner, [string[]]$arguments) {
    & $runner @arguments 2>&1 | Tee-Object -FilePath (Join-Path $out "$label.log")
    if ($LASTEXITCODE) { $failures.Add("$label exited with $LASTEXITCODE") }
}

foreach ($mode in @('standalone', 'game')) {
    $managedDll = Join-Path $managed 'LoopbackTcp.dll'
    Invoke-Fixture "managed-$mode" dotnet @($managedDll, $mode, '--guests', $guests)
    if ($nkg) { Invoke-Fixture "managed-$mode-nkg" dotnet @($managedDll, $mode, '--nkg', $nkg) }
    if ($PublishNative) {
        $nativeExe = Join-Path $native 'LoopbackTcp.exe'
        Invoke-Fixture "native-$mode" $nativeExe @($mode, '--guests', $guests)
        if ($nkg) { Invoke-Fixture "native-$mode-nkg" $nativeExe @($mode, '--nkg', $nkg) }
    }
}
if ($failures.Count) { throw "Loopback TCP smoke failures in $out`n$($failures -join "`n")" }
