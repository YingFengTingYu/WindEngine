param(
    [string]$FixtureRoot,
    [string]$OutputDirectory,
    [string]$WindRunner,
    [string]$LeanRun
)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$FixtureRoot) { $FixtureRoot = Join-Path $repo 'artifacts/coreclr-contracts' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/array-type-allocation' }
$root = (Resolve-Path -LiteralPath $FixtureRoot).Path
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName

$baseline = Get-Content -Raw (Join-Path $PSScriptRoot '../CoreClrOracle/upstream-baseline.json') | ConvertFrom-Json
$revision = $baseline.revision
$bcl = Join-Path $root "archives/leanclr-$revision/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0"
$coreLib = Join-Path $bcl 'System.Private.CoreLib.dll'
$coreLibHash = (Get-FileHash -LiteralPath $coreLib).Hash
if ($coreLibHash -ne $baseline.coreLibSha256) { throw 'Unexpected LeanCLR CoreLib image.' }
$pinnedCli = !$LeanRun
if ($pinnedCli) { $LeanRun = Join-Path $root 'archives/coreclr-runner/bin/leanrun.exe' }
$LeanRun = (Resolve-Path -LiteralPath $LeanRun).Path
$leanRunHash = (Get-FileHash -LiteralPath $LeanRun).Hash
if ($pinnedCli -and $leanRunHash -ne $baseline.cliSha256) { throw 'Unexpected cached LeanCLR executable.' }

$sdk = Join-Path $out 'sdk'
$dotnet = (Get-Command dotnet).Source
& $dotnet build (Join-Path $PSScriptRoot 'ArrayTypeAllocation.csproj') --artifacts-path $sdk -c Release -m:1 --nologo -v:q
if ($LASTEXITCODE) { throw 'Array allocation guest build failed.' }
if (!$WindRunner) {
    & $dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') --artifacts-path $sdk -c Release -m:1 --nologo -v:q
    if ($LASTEXITCODE) { throw 'Wind runner build failed.' }
    $WindRunner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
}
$WindRunner = (Resolve-Path -LiteralPath $WindRunner).Path
$guest = Join-Path $sdk 'bin/ArrayTypeAllocation/release/ArrayTypeAllocation.dll'

function Invoke-Probe([string]$Program, [string[]]$Arguments, [string]$Name) {
    $start = [Diagnostics.ProcessStartInfo]::new($Program)
    $start.WorkingDirectory = $out
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $timedOut = !$process.WaitForExit(12000)
        if ($timedOut) { $process.Kill($true); $process.WaitForExit() }
        $raw = $stdout.GetAwaiter().GetResult()
        $err = $stderr.GetAwaiter().GetResult()
        [IO.File]::WriteAllText((Join-Path $out "$Name.stdout.log"), $raw)
        [IO.File]::WriteAllText((Join-Path $out "$Name.stderr.log"), $err)
        [ordered]@{
            exit = $process.ExitCode
            timedOut = $timedOut
            result = @($raw -split '\r?\n' | Where-Object { $_.StartsWith('result=', [StringComparison]::Ordinal) })
            ok = $raw -match '(?m)^ok!\r?$'
        }
    }
    finally { $process.Dispose() }
}

$expected = [ordered]@{
    Vector = @('1,2,17,0')
    Jagged = @('True,31,True')
    Matrix = @('2,2,3,23')
    ShiftedMatrix = @('-2,6,6,29')
    EmptyVector = @('True,0,-1')
    ShiftedRankOne = @('True,-4,-2,37')
    ZeroBoundRankOne = @('True,0,41')
    OpenElement = @('NotSupportedException')
    Validation = @(
        'ArgumentNullException:arrayType'
        'ArgumentNullException:lengths'
        'ArgumentNullException:lowerBounds'
        'ArgumentOutOfRangeException:length'
        'ArgumentException:arrayType'
        'ArgumentException:arrayType'
        'ArgumentException:'
        'ArgumentException:'
        'ArgumentException:'
        'ArgumentOutOfRangeException:lengths[1]'
    )
}
$leanClrDifferences = @{
    ShiftedMatrix = @('-2,-1,6,29')
    ShiftedRankOne = @('True,-4,2,37')
    ZeroBoundRankOne = @('False,0,41')
    OpenElement = @('accepted')
}
$rows = [ordered]@{}
$failures = [Collections.Generic.List[string]]::new()
foreach ($case in $expected.Keys) {
    $rows[$case] = [ordered]@{
        desktop = Invoke-Probe $dotnet @($guest, $case) "$case.desktop"
        leanClr = Invoke-Probe $LeanRun @('-l', (Split-Path $guest), '-l', $bcl, '-e', "ArrayRewards::$case", 'ArrayTypeAllocation') "$case.leanclr"
        wind = Invoke-Probe $dotnet @($WindRunner, $guest, 'ArrayRewards', $case, 'default') "$case.wind"
    }

    foreach ($runtime in $rows[$case].Keys) {
        $row = $rows[$case][$runtime]
        $values = if ($runtime -eq 'leanClr' -and $leanClrDifferences.ContainsKey($case)) { $leanClrDifferences[$case] } else { $expected[$case] }
        $lines = ($values | ForEach-Object { "result=$_" }) -join "`n"
        if ($row.exit -ne 0 -or $row.timedOut -or ($runtime -eq 'leanClr' -and !$row.ok) -or ($row.result -join "`n") -cne $lines) {
            $failures.Add("$case on $runtime")
        }
    }
}
[ordered]@{
    leanClrRevision = $revision
    leanClrMatchesCachedExecutable = $leanRunHash -eq $baseline.cliSha256
    leanClrSha256 = $leanRunHash
    coreLibSha256 = $coreLibHash
    guestSha256 = (Get-FileHash -LiteralPath $guest).Hash
    windSha256 = (Get-FileHash -LiteralPath (Join-Path (Split-Path $WindRunner) 'WindEngine.Mod.DotNet.dll')).Hash
    cases = $rows
} | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $out 'observations.json') -Encoding utf8
if ($failures.Count) { throw "Array allocation differences: $($failures -join ', '). See $out." }
Write-Host "$($rows.Count) array allocation entries matched their expected outcomes. See $out."
