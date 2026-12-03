#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string]$Runner,
    [string]$OutputDirectory,
    [switch]$CompareLeanClr,
    [switch]$StagePlayer
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/../../..").Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-tuple-layouts/callbacks' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$runnerPath = (Resolve-Path -LiteralPath $Runner).Path
$sdk = Join-Path $out 'sdk'
$type = 'ValueTupleCallbacks'
$failures = [Collections.Generic.List[string]]::new()

function Write-FirstDifferences([string]$Directory, $Report) {
    $differences = @(foreach ($case in $Report.cases) {
        $engines = @()
        if (!$case.windMatched) { $engines += 'wind' }
        if ($Report.leanClrRevision -and !$case.leanMatched) { $engines += 'lean' }
        foreach ($engine in $engines) {
            $log = Join-Path $Directory $case.case
            $expected = [IO.File]::ReadAllLines("$log.clr.stdout.log")
            if ($engine -eq 'lean') { $expected += 'ok!' }
            $actual = [IO.File]::ReadAllLines("$log.$engine.stdout.log")
            $line = 0
            while ($line -lt $expected.Count -and $line -lt $actual.Count -and $expected[$line] -ceq $actual[$line]) {
                $line++
            }
            $stderr = @([IO.File]::ReadLines("$log.$engine.stderr.log") | Select-Object -First 8)
            $cause = $stderr | Where-Object { $_ -match ' ---> |^System\..*Exception' } | Select-Object -First 1
            if (!$cause) { $cause = $stderr | Select-Object -First 1 }
            [ordered]@{
                case = $case.case
                engine = $engine
                stdoutLine = if ($line -lt $expected.Count -or $line -lt $actual.Count) { $line + 1 }
                expected = if ($line -lt $expected.Count) { $expected[$line] }
                actual = if ($line -lt $actual.Count) { $actual[$line] }
                stderr = $cause
            }
        }
    })
    ConvertTo-Json -InputObject $differences -Depth 3 | Set-Content -LiteralPath (Join-Path $Directory 'first-differences.json')
}

dotnet build "$PSScriptRoot/$type.csproj" -c Release --artifacts-path $sdk --nologo -v:q
if ($LASTEXITCODE) { throw 'Building the ValueTuple callback guest failed.' }

$suites = @(foreach ($framework in 'net10.0', 'net11.0') {
    $guest = Join-Path $sdk "bin/$type/release_$framework/$type.dll"
    $selectors = @(dotnet $runnerPath --selectors $guest $type)
    if ($LASTEXITCODE -or !$selectors.Count) { throw "Could not find selectors in $guest." }
    $directory = Join-Path $out "source-$framework"
    $parameters = @{
        Guest = $guest; GuestType = $type; Runner = $runnerPath; Cases = $selectors
        OutputDirectory = $directory
        CompareLeanClr = $CompareLeanClr -and $framework -eq 'net10.0'
    }
    try {
        & "$PSScriptRoot/../CoreClrOracle/compare-guest.ps1" @parameters | Out-Null
    }
    catch {
        if (!$_.Exception.Message.StartsWith('Fixture observations differ.', [StringComparison]::Ordinal)) {
            throw
        }
    }
    $report = Get-Content -LiteralPath (Join-Path $directory 'comparison.json') -Raw | ConvertFrom-Json
    Write-FirstDifferences $directory $report
    $windFailures = @($report.cases | Where-Object { !$_.windMatched })
    if ($windFailures.Count) {
        $failures.Add("$framework Wind differences in $($windFailures.case -join ', '). See $directory/first-differences.json.")
    }
    else {
        Write-Host "$framework Wind matched all $($report.cases.Count) callback selectors."
    }
    if ($parameters.CompareLeanClr) {
        $leanFailures = @($report.cases | Where-Object { !$_.leanMatched })
        Write-Host "$framework LeanCLR differed on $($leanFailures.Count) of $($report.cases.Count) callback selectors."
    }
    @{ Name = "$type-$framework"; Guest = $guest; Type = $type; Framework = $framework; Selectors = $selectors }
})

if ($StagePlayer) {
    & "$PSScriptRoot/../MemoryViews/stage-player.ps1" -Runner $runnerPath -Suites $suites -OutputDirectory (Join-Path $out 'player')
}
if ($failures.Count) { throw ($failures -join [Environment]::NewLine) }
