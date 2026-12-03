[CmdletBinding(DefaultParameterSetName = 'Wind')]
param(
    [string]$OutputDirectory,
    [Parameter(Mandatory, ParameterSetName = 'Upstream')][string]$LeanCli,
    [Parameter(Mandatory, ParameterSetName = 'Upstream')][string]$LeanBclDirectory
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-delegate-multicast' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdk = Join-Path $out 'sdk'
$flags = @('--artifacts-path', $sdk, '-c', 'Release', '-m:1', '--nologo', '-v:q')
dotnet build (Join-Path $PSScriptRoot 'Multicast.csproj') @flags
if ($LASTEXITCODE) { throw 'Could not build the multicast delegate fixture.' }
dotnet build (Join-Path $PSScriptRoot '../../CoreClrOracle/WindRunner.csproj') @flags
if ($LASTEXITCODE) { throw 'Could not build the mod runner.' }

$fixture = Join-Path $sdk 'bin/Multicast/release/Multicast.dll'
$runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
$type = 'MulticastCases'
$cases = @(dotnet $runner --selectors $fixture $type)
if ($LASTEXITCODE -or !$cases.Count) { throw 'Could not discover the multicast delegate fixture cases.' }
if ($LeanCli) {
    $LeanCli = (Resolve-Path -LiteralPath $LeanCli).Path
    $LeanBclDirectory = (Resolve-Path -LiteralPath $LeanBclDirectory).Path
}

function Read-Observation($Executable, $Arguments, $Log) {
    $stdout = @(& $Executable @Arguments 2>"$Log.stderr.log")
    $exitCode = $LASTEXITCODE
    [IO.File]::WriteAllLines("$Log.stdout.log", [string[]]$stdout)
    return @{ Lines = $stdout; Code = $exitCode }
}

$results = foreach ($case in $cases) {
    $logs = Join-Path $out $case
    $clr = Read-Observation 'dotnet' @($fixture, $case) "$logs.clr"
    $wind = Read-Observation 'dotnet' @($runner, $fixture, $type, $case, 'default') "$logs.wind"
    $reference = $clr.Lines -join "`n"
    $validReference = $clr.Code -eq 0 -and $reference.Length -gt 0
    $matched = $validReference -and $wind.Code -eq 0 -and ($wind.Lines -join "`n") -ceq $reference
    $row = [ordered]@{
        case = $case
        clrExit = $clr.Code
        windExit = $wind.Code
        observations = $clr.Lines.Count
        matched = $matched
    }
    if ($LeanCli) {
        $lean = Read-Observation $LeanCli @('-l', (Split-Path $fixture), '-l', $LeanBclDirectory,
            '-e', "${type}::$case", 'Multicast') "$logs.lean"
        $row.leanExit = $lean.Code
        $row.leanMatched = $validReference -and $lean.Code -eq 0 -and $lean.Lines[-1] -ceq 'ok!' -and
            ($lean.Lines | Select-Object -SkipLast 1 | Join-String -Separator "`n") -ceq $reference
    }
    [pscustomobject]$row
}

$summary = [ordered]@{
    guestSha256 = (Get-FileHash -LiteralPath $fixture).Hash
    backendSha256 = (Get-FileHash -LiteralPath (Join-Path (Split-Path $runner) 'WindEngine.Mod.DotNet.dll')).Hash
    cases = $results
}
if ($LeanCli) {
    $summary.leanCliSha256 = (Get-FileHash -LiteralPath $LeanCli).Hash
    $summary.leanCoreLibSha256 = (Get-FileHash -LiteralPath (Join-Path $LeanBclDirectory 'System.Private.CoreLib.dll')).Hash
    $upstreamMatches = @($results | Where-Object leanMatched).Count
    Write-Output "LeanCLR matched $upstreamMatches of $($results.Count) CoreCLR cases."
}
$summary | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $out 'comparison.json')
$failed = @($results | Where-Object { !$_.matched } | ForEach-Object case)
if ($failed.Count) { throw "CoreCLR and Wind differed in $($failed -join ', '). See $out." }
$observations = ($results | Measure-Object -Property observations -Sum).Sum
Write-Output "Wind and CoreCLR matched all $observations multicast delegate observations across $($results.Count) cases."
