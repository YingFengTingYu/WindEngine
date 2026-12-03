[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $NativeX64Evidence,
    [Parameter(Mandatory)] [string] $Destination
)
$ErrorActionPreference = 'Stop'
$evidence = (Resolve-Path -LiteralPath $NativeX64Evidence).Path
$results = Get-Content -LiteralPath (Join-Path $evidence 'results.json') -Raw | ConvertFrom-Json
$files = [ordered]@{}

function Copy-ReplayFile([string] $RelativeSource, [string] $File, [string] $ExpectedHash, [string] $SourceRoot = $evidence) {
    $source = Join-Path $SourceRoot $RelativeSource
    $target = Join-Path $Destination $File
    $sha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $source).Hash
    if ($ExpectedHash -and $sha256 -ne $ExpectedHash) {
        throw "The recorded desktop replay hash differs from $source."
    }
    [void][IO.Directory]::CreateDirectory((Split-Path -Parent $target))
    Copy-Item -LiteralPath $source -Destination $target -Force
    $files.Add($File, $sha256)
}

foreach ($mode in 'off', 'on') {
    $frame = $results.frames | Where-Object compilerMode -eq $mode
    if (!$frame.guestSha256 -or !$frame.pdbSha256) { throw "Missing FrameGuest hashes for runtime-async=$mode." }
    $source = "frame-modes/$mode/sdk/bin/FrameGuest/release"
    $target = "frames/$mode"
    Copy-ReplayFile "$source/FrameGuest.dll" "$target/FrameGuest.dll" $frame.guestSha256
    Copy-ReplayFile "$source/FrameGuest.pdb" "$target/FrameGuest.pdb" $frame.pdbSha256
}

if (!$results.contractGuestSha256) { throw 'Missing the runtime async desktop contract guest hash.' }
Copy-ReplayFile 'contracts/replay/RuntimeAsyncGuest.dll' 'contracts/RuntimeAsyncGuest.dll' $results.contractGuestSha256
Copy-ReplayFile 'contracts/replay/guest.sha256' 'contracts/guest.sha256'
Copy-ReplayFile 'contracts/replay/clr.log' 'contracts/clr.log'

$frameworkReplay = 'target-frameworks/replay'
$frameworkCases = Get-Content -Raw -LiteralPath (Join-Path $evidence "$frameworkReplay/clr.json") | ConvertFrom-Json
Copy-ReplayFile "$frameworkReplay/clr.json" 'frameworks/clr.json'
foreach ($framework in 'net10.0', 'net11.0') {
    $fixture = $frameworkCases | Where-Object Name -eq "gameplay-$framework"
    if (!$fixture.Sha256 -or $fixture.Entry -ne 'FrameworkGuest.dll') {
        throw "Missing CLR reference metadata for $framework gameplay."
    }
    $guest = "gameplay-$framework/FrameworkGuest.dll"
    Copy-ReplayFile "$frameworkReplay/$guest" "frameworks/$guest" $fixture.Sha256
}

Copy-ReplayFile 'target-frameworks/bcl-replay/clr.json' 'bcl/clr.json'
foreach ($fixture in 'net11-bcl', 'net11-ordinal-casing') {
    Copy-ReplayFile "target-frameworks/bcl-replay/$fixture/NewBcl.dll" "bcl/$fixture/NewBcl.dll"
}

$oracle = Join-Path $evidence 'target-frameworks/sdk/bin/NewBcl/release/NewBcl.dll'
if ((Get-FileHash -Algorithm SHA256 -LiteralPath $oracle).Hash -ne $files['bcl/net11-ordinal-casing/NewBcl.dll']) {
    throw 'The invariant CLR comparison must execute the exact staged ordinal guest.'
}
$control = [IO.Directory]::CreateTempSubdirectory('windengine-ordinal-')
$priorInvariant = $env:DOTNET_SYSTEM_GLOBALIZATION_INVARIANT
try {
    $env:DOTNET_SYSTEM_GLOBALIZATION_INVARIANT = '1'
    & dotnet $oracle $control.FullName
    if ($LASTEXITCODE -ne 0) { throw 'The invariant .NET 11 ordinal oracle failed.' }
    Copy-ReplayFile 'clr.json' 'bcl-invariant/clr.json' -SourceRoot $control.FullName
} finally {
    $env:DOTNET_SYSTEM_GLOBALIZATION_INVARIANT = $priorInvariant
    if ($control.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath())) {
        Remove-Item -LiteralPath $control.FullName -Recurse -Force
    }
}
@{ package = $results.package; files = $files } | ConvertTo-Json -Depth 3 |
    Set-Content -Encoding utf8 -LiteralPath (Join-Path $Destination 'manifest.json')
