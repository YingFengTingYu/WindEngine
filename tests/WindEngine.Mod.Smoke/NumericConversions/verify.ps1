param(
    [string]$ModPackageVersion,
    [string]$OutputDirectory,
    [string]$LeanClrFixtureRoot
)

$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) {
    $runtime = if ($ModPackageVersion) { $ModPackageVersion } else { 'source' }
    $OutputDirectory = Join-Path $repo "artifacts/numeric-conversions/$runtime"
}
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdk = Join-Path $out 'sdk'
$dotnet = (Get-Command dotnet).Source

& $dotnet build (Join-Path $PSScriptRoot 'NumericConversions.csproj') --artifacts-path $sdk -c Release -m:1 --nologo -v:q
if ($LASTEXITCODE) { throw 'Numeric conversion fixture build failed.' }
$guest = Join-Path $sdk 'bin/NumericConversions/release/NumericConversions.dll'

$runnerProperties = @()
if ($ModPackageVersion) { $runnerProperties += "-p:ModPackageVersion=$ModPackageVersion" }
& $dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') --artifacts-path $sdk -c Release -m:1 --nologo -v:q @runnerProperties
if ($LASTEXITCODE) { throw 'Wind runner build failed.' }
$runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'

$leanRun = $null
$revision = $null
if ($LeanClrFixtureRoot) {
    $LeanClrFixtureRoot = (Resolve-Path -LiteralPath $LeanClrFixtureRoot).Path
    $baseline = Get-Content -Raw (Join-Path $PSScriptRoot '../CoreClrOracle/upstream-baseline.json') | ConvertFrom-Json
    $revision = $baseline.revision
    $bcl = Join-Path $LeanClrFixtureRoot "archives/leanclr-$revision/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0"
    $coreLib = Join-Path $bcl 'System.Private.CoreLib.dll'
    $leanRun = Join-Path $LeanClrFixtureRoot 'archives/coreclr-runner/bin/leanrun.exe'
    if ((Get-FileHash -LiteralPath $leanRun).Hash -ne $baseline.cliSha256 -or
        (Get-FileHash -LiteralPath $coreLib).Hash -ne $baseline.coreLibSha256) {
        throw 'Unexpected LeanCLR CLI or CoreLib image.'
    }
}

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
        [IO.File]::WriteAllText((Join-Path $out "$Name.stdout.log"), $raw)
        [IO.File]::WriteAllText((Join-Path $out "$Name.stderr.log"), $stderr.GetAwaiter().GetResult())
        [ordered]@{
            exit = $process.ExitCode
            timedOut = $timedOut
            result = @($raw -split '\r?\n' | Where-Object { $_.StartsWith('result=', [StringComparison]::Ordinal) })
        }
    }
    finally { $process.Dispose() }
}

$rows = [ordered]@{}
$failures = [Collections.Generic.List[string]]::new()
foreach ($case in @('SignedSingle', 'UnsignedSingle', 'Checked')) {
    $rows[$case] = [ordered]@{
        desktop = Invoke-Probe $dotnet @($guest, $case) "$case.desktop"
        wind = Invoke-Probe $dotnet @($runner, $guest, 'ConversionCases', $case, 'default') "$case.wind"
    }
    if ($leanRun) {
        $rows[$case].leanClr = Invoke-Probe $leanRun @('-l', (Split-Path $guest), '-l', $bcl, '-e', "ConversionCases::$case", 'NumericConversions') "$case.leanclr"
    }
    $desktop = $rows[$case].desktop
    $wind = $rows[$case].wind
    if ($desktop.exit -ne 0 -or $desktop.timedOut -or !$desktop.result.Count -or
        $wind.exit -ne 0 -or $wind.timedOut -or ($desktop.result -join "`n") -cne ($wind.result -join "`n")) {
        $failures.Add($case)
        Write-Host "Desktop $case"
        $desktop.result | Write-Host
        Write-Host "Wind $case"
        $wind.result | Write-Host
    }
}

[ordered]@{
    modPackageVersion = $ModPackageVersion
    guestSha256 = (Get-FileHash -LiteralPath $guest).Hash
    windSha256 = (Get-FileHash -LiteralPath (Join-Path (Split-Path $runner) 'WindEngine.Mod.DotNet.dll')).Hash
    leanClrRevision = $revision
    cases = $rows
} | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $out 'observations.json') -Encoding utf8

if ($failures.Count) { throw "Numeric conversion differences in $($failures -join ', '). See $out." }
Write-Host "$($rows.Count) numeric conversion groups match desktop CoreCLR. See $out."
