param([string]$OutputDirectory, [string]$FixtureRoot)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.Parent.FullName
$oracle = Join-Path $PSScriptRoot '../../CoreClrOracle'
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-delegate-names' }
if (!$FixtureRoot) { $FixtureRoot = Join-Path $repo 'artifacts/coreclr-contracts' }
$output = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdk = Join-Path $output 'sdk'
$build = @('-c', 'Release', '-m:1', '--nologo', '-v:q', '--artifacts-path', $sdk)
dotnet build (Join-Path $PSScriptRoot 'DelegateNames.csproj') @build
if ($LASTEXITCODE) { throw 'Building the named delegate DLL failed.' }
dotnet build (Join-Path $oracle 'WindRunner.csproj') @build
if ($LASTEXITCODE) { throw 'Building the mod host failed.' }

$guest = Join-Path $sdk 'bin/DelegateNames/release/DelegateNames.dll'
$runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
$desktopLog = Join-Path $output 'desktop.log'
$windLog = Join-Path $output 'wind.log'
dotnet $guest *> $desktopLog
if ($LASTEXITCODE) { throw "Desktop guest failed. See $desktopLog." }
dotnet $runner $guest Observation Run default *> $windLog
if ($LASTEXITCODE) { throw "Wind guest failed. See $windLog." }
$desktop = @(Get-Content -LiteralPath $desktopLog)
$wind = @(Get-Content -LiteralPath $windLog)
if (($desktop -join "`n") -cne ($wind -join "`n")) { throw "Named delegate behavior differs from desktop .NET. See $output." }

$baseline = Get-Content -Raw (Join-Path $oracle 'upstream-baseline.json') | ConvertFrom-Json
$cli = Join-Path $FixtureRoot 'archives/coreclr-runner/bin/leanrun.exe'
$bcl = Join-Path $FixtureRoot "archives/leanclr-$($baseline.revision)/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0"
$corelib = Join-Path $bcl 'System.Private.CoreLib.dll'
$receipt = [ordered]@{
    guestSha256 = (Get-FileHash -LiteralPath $guest).Hash
    windSha256 = (Get-FileHash -LiteralPath (Join-Path (Split-Path $runner) 'WindEngine.Mod.DotNet.dll')).Hash
    desktopWindMatches = $desktop.Count
}
if ((Test-Path -LiteralPath $cli) -and (Test-Path -LiteralPath $corelib)) {
    $receipt.leanClrSha256 = (Get-FileHash -LiteralPath $cli).Hash
    $receipt.coreLibSha256 = (Get-FileHash -LiteralPath $corelib).Hash
    if ($receipt.leanClrSha256 -ne $baseline.cliSha256 -or $receipt.coreLibSha256 -ne $baseline.coreLibSha256) {
        throw 'The LeanCLR executable or CoreLib differs from the pinned baseline.'
    }

    $leanLog = Join-Path $output 'leanclr.log'
    & $cli -l (Split-Path $guest) -l $bcl -e 'Observation::Run' DelegateNames *> $leanLog
    $receipt.leanClrExitCode = $LASTEXITCODE
    $lean = Get-Content -Raw -LiteralPath $leanLog
    if (!$receipt.leanClrExitCode -or $lean -cnotmatch 'P/Invoke invoker not implemented for method: System\.Delegate::<BindToMethodName>' -or
        $lean -cnotmatch 'System\.NotSupportedException') {
        throw "Unexpected pinned LeanCLR observation. See $leanLog."
    }
    Write-Output 'Pinned LeanCLR reached BindToMethodName and reported System.NotSupportedException.'
}
else {
    Write-Output 'Pinned LeanCLR executable and CoreLib are required for the upstream observation.'
}
$receipt | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $output 'comparison.json')
Write-Output "Desktop .NET and Wind matched all $($desktop.Count) named delegate observations."
