param(
    [string]$OutputDirectory,
    [string]$Guest,
    [string]$WindRunner,
    [switch]$CompareLeanClr
)

$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-array-segments' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$oracle = Join-Path $PSScriptRoot '../CoreClrOracle'
$flags = @('-c', 'Release', '-m:1', '--nologo', '-v:q')
if (!$Guest) {
    $guestSdk = Join-Path $out 'guest-sdk'
    dotnet build (Join-Path $PSScriptRoot 'ArraySegments.csproj') --artifacts-path $guestSdk @flags
    if ($LASTEXITCODE) { throw 'Array segment guest build failed.' }
    $Guest = Join-Path $guestSdk 'bin/ArraySegments/release/ArraySegments.dll'
}
$Guest = (Resolve-Path -LiteralPath $Guest).Path
if (!$WindRunner) {
    $runnerSdk = Join-Path $out 'runner-sdk'
    dotnet build (Join-Path $oracle 'WindRunner.csproj') --artifacts-path $runnerSdk @flags
    if ($LASTEXITCODE) { throw 'Wind runner build failed.' }
    $WindRunner = Join-Path $runnerSdk 'bin/WindRunner/release/WindRunner.dll'
}

$cases = 'SegmentViews', 'SegmentDefaults', 'SegmentCovariance', 'SegmentCopyAndEnumeration'
& (Join-Path $oracle 'compare-guest.ps1') -Guest $Guest -GuestType 'ArraySegments' -Runner $WindRunner `
    -OutputDirectory (Join-Path $out 'views') -Cases $cases -CompareLeanClr:$CompareLeanClr
& (Join-Path $oracle 'compare-guest.ps1') -Guest $Guest -GuestType 'ArraySegments' -Runner $WindRunner `
    -OutputDirectory (Join-Path $out 'bounds') -Cases @('SegmentBounds')

if ($CompareLeanClr) {
    $baseline = Get-Content -Raw (Join-Path $oracle 'upstream-baseline.json') | ConvertFrom-Json
    $archives = Join-Path $repo 'artifacts/coreclr-contracts/archives'
    $lean = Join-Path $archives 'coreclr-runner/bin/leanrun.exe'
    $bcl = Join-Path $archives "leanclr-$($baseline.revision)/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0"
    $log = Join-Path $out 'bounds/SegmentBounds.lean.log'
    $PSNativeCommandUseErrorActionPreference = $false
    & $lean -l (Split-Path $Guest) -l $bcl -e 'ArraySegments::SegmentBounds' 'ArraySegments' *> $log
    if (!$LASTEXITCODE -or !(Select-String -LiteralPath $log -Pattern '^System.InvalidOperationException: short copy destination$' -Quiet)) {
        throw "Unexpected pinned LeanCLR result in SegmentBounds. See $log."
    }
    Write-Output "Pinned LeanCLR differs in the exception parameter for a short copy destination. See $log."
}
