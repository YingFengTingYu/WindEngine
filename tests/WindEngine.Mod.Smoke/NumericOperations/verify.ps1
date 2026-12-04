#Requires -Version 7.4
param(
    [string]$OutputDirectory,
    [string]$X86Dotnet,
    [string]$FrozenVersion,
    [switch]$CompareLeanClr
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/numeric-operations/verification' }
$out = (New-Item -ItemType Directory -Force $OutputDirectory).FullName
$dotnet = (Get-Command dotnet).Source
$ilasm = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/ilasm.exe'
$guest = Join-Path $out 'NumericOperations.dll'
& $ilasm /exe "/output:$guest" (Join-Path $PSScriptRoot 'NumericOperations.il') *> (Join-Path $out 'ilasm.log')
if ($LASTEXITCODE) { throw "IL assembly failed. See $out/ilasm.log." }
'{"runtimeOptions":{"tfm":"net10.0","rollForward":"Disable","framework":{"name":"Microsoft.NETCore.App","version":"10.0.15"}}}' |
    Set-Content -LiteralPath (Join-Path $out 'NumericOperations.runtimeconfig.json')

function Build-Runner([string]$Directory, [string[]]$BuildProperties) {
    & $dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') --artifacts-path $Directory `
        -c Release --nologo -v:q -m:1 @BuildProperties | Out-Host
    if ($LASTEXITCODE) { throw "Wind runner build failed for $Directory." }
    Join-Path $Directory 'bin/WindRunner/release/WindRunner.dll'
}

function Run-Probe([string]$Executable, [string[]]$Arguments, [string]$Name) {
    $start = [Diagnostics.ProcessStartInfo]::new($Executable)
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
        if (!$process.WaitForExit(12000)) { $process.Kill($true); $process.WaitForExit(); throw "$Name timed out." }
        $text = $stdout.GetAwaiter().GetResult()
        $errors = $stderr.GetAwaiter().GetResult()
        [IO.File]::WriteAllText((Join-Path $out "$Name.stdout.log"), $text)
        [IO.File]::WriteAllText((Join-Path $out "$Name.stderr.log"), $errors)
        [ordered]@{
            exit = $process.ExitCode
            lines = @(($text.TrimStart([char]0xFEFF).Trim() -split '\r?\n') | Where-Object { $_ -and $_ -cne 'ok!' })
        }
    }
    finally { $process.Dispose() }
}

function Assert-Output($Run, [string[]]$Expected, [string]$Name) {
    if ($Run.exit -ne 0 -or ($Run.lines -join "`n") -cne ($Expected -join "`n")) {
        $failures.Add($Name)
    }
}

$runner = Build-Runner (Join-Path $out 'source') @()
if ($FrozenVersion) { $frozenRunner = Build-Runner (Join-Path $out 'frozen') @("-p:ModPackageVersion=$FrozenVersion") }
$expected = [ordered]@{
    x64 = @{
        MixedComparisons = '1', '1', '0', '0'
        MixedArithmetic = '4294967295', '0', '4294967295', '6148914691236517205', '4294967295'
        Unordered = '6', '6', '1', '1'
    }
    x86 = @{
        MixedComparisons = '1', '1', '1', '1'
        MixedArithmetic = '4294967295', '0', '4294967295', '1431655765', '1'
        Unordered = '6', '6', '1', '1'
    }
}
$legacyArithmetic = '18446744073709551615', 'overflow', '18446744073709551615', '6148914691236517205', '4294967295'
$cases = 'MixedComparisons', 'MixedArithmetic', 'Unordered'
$hosts = [ordered]@{ x64 = $dotnet }
if ($X86Dotnet) { $hosts.x86 = (Resolve-Path -LiteralPath $X86Dotnet).Path }
$rows = [ordered]@{}
$failures = [Collections.Generic.List[string]]::new()
foreach ($architecture in $hosts.Keys) {
    $hostDotnet = $hosts[$architecture]
    $rows[$architecture] = [ordered]@{}
    foreach ($case in $cases) {
        $want = $expected[$architecture][$case]
        $desktop = Run-Probe $hostDotnet @($guest, $case) "$architecture.$case.clr"
        $wind = Run-Probe $hostDotnet @($runner, $guest, 'NumericOperations', $case, 'default') "$architecture.$case.wind"
        $mono = Run-Probe $hostDotnet @($runner, $guest, 'NumericOperations', $case, 'mono') "$architecture.$case.wind-mono"
        $rows[$architecture][$case] = [ordered]@{ desktop = $desktop; wind = $wind; windMono = $mono }
        Assert-Output $desktop $want "$architecture/$case CLR"
        Assert-Output $wind $want "$architecture/$case Wind"
        $monoWant = if ($architecture -eq 'x64' -and $case -eq 'MixedArithmetic') { $legacyArithmetic } else { $want }
        Assert-Output $mono $monoWant "$architecture/$case Wind Mono"

        if ($FrozenVersion) {
            $frozen = Run-Probe $hostDotnet @($frozenRunner, $guest, 'NumericOperations', $case, 'default') "$architecture.$case.frozen"
            $rows[$architecture][$case].frozen = $frozen
            $before = if ($architecture -eq 'x64' -and $case -eq 'MixedComparisons') { '0', '0', '0', '0' } else { $monoWant }
            Assert-Output $frozen $before "$architecture/$case frozen Wind"
        }
    }
}

if ($CompareLeanClr) {
    $cache = Join-Path $repo 'artifacts/leanclr-conformance'
    $revision = '71e023be66f17e98f649c5316903b861a5f852bd'
    $lean = Join-Path $cache 'official-cli/build/bin/leanrun.exe'
    $bcl = Join-Path $cache "source/leanclr-$revision/src/libraries/mono-4.5"
    if (!(Test-Path -LiteralPath $lean) -or !(Test-Path -LiteralPath $bcl)) {
        throw 'Prepare the pinned LeanCLR with Conformance/OfficialCli/compare.ps1 first.'
    }
    $rows.lean = [ordered]@{}
    foreach ($case in $cases) {
        $observed = Run-Probe $lean @('-l', $out, '-l', $bcl, '-e', "NumericOperations::$case", 'NumericOperations') "x64.$case.lean"
        $rows.lean[$case] = $observed
        if ($case -eq 'MixedComparisons') {
            $errors = Get-Content -LiteralPath (Join-Path $out "x64.$case.lean.stderr.log") -Raw
            if ($observed.exit -eq 0 -or ($errors + ($observed.lines -join "`n")) -notmatch 'System.ExecutionEngineException') {
                $failures.Add('LeanCLR mixed-comparison refusal')
            }
        }
        else {
            $leanWant = if ($case -eq 'MixedArithmetic') { $legacyArithmetic } else { $expected.x64.Unordered }
            Assert-Output $observed $leanWant "LeanCLR/$case"
        }
    }
    $leanSha = (Get-FileHash -LiteralPath $lean).Hash
    $monoCoreSha = (Get-FileHash -LiteralPath (Join-Path $bcl 'mscorlib.dll')).Hash
}

[ordered]@{
    guestSha256 = (Get-FileHash -LiteralPath $guest).Hash
    windSha256 = (Get-FileHash -LiteralPath (Join-Path (Split-Path $runner) 'WindEngine.Mod.DotNet.dll')).Hash
    frozenVersion = $FrozenVersion
    leanClrRevision = $revision
    leanClrCliSha256 = $leanSha
    leanClrCoreLibSha256 = $monoCoreSha
    cases = $rows
    failures = $failures.ToArray()
} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $out 'observations.json')
if ($failures.Count) { throw "Unexpected numeric results for $($failures -join ', '). See $out." }
Write-Output "Numeric operations matched the expected results. See $out/observations.json."
