param([string]$ReferenceDirectory, [string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.Parent.FullName
$revision = '71e023be66f17e98f649c5316903b861a5f852bd'
$cache = Join-Path $repo 'artifacts/leanclr-conformance'
$upstream = Join-Path $cache "source/leanclr-$revision"
$official = Join-Path $cache 'official-cli/build/bin/leanrun.exe'
if (!(Test-Path -LiteralPath $official)) { throw 'Build the pinned leanrun with compare.ps1 first.' }
if (!$ReferenceDirectory) { $ReferenceDirectory = Join-Path $repo 'artifacts/mod-conformance-final/default' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $cache 'official-cli/full-suite' }
$output = [IO.Path]::GetFullPath($OutputDirectory)
$null = New-Item -ItemType Directory -Force -Path $output
$refs = Join-Path $upstream 'src/libraries/mono-4.5'
$program = Join-Path $upstream 'src/tests/managed/RunTests/Program.cs'
$assemblyInfo = Join-Path $upstream 'src/tests/managed/RunTests/Properties/AssemblyInfo.cs'
$snapshot = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'published-baseline.json') | ConvertFrom-Json
if ((Get-FileHash -LiteralPath (Join-Path $refs 'mscorlib.dll')).Hash -ne $snapshot.sha256.monoMscorlib) { throw 'Changed Mono BCL.' }

$suitePaths = @()
$inputHashes = [ordered]@{}
foreach ($suite in @('CoreTests','CorlibTests','AotTests','ILTests')) {
    $report = Join-Path $ReferenceDirectory $suite
    $summary = Get-Content -Raw -LiteralPath (Join-Path $report 'summary.json') | ConvertFrom-Json
    if ($summary.revision -ne $revision -or $summary.suite -ne $suite -or $summary.filter) { throw "Wrong input report for $suite." }
    $source = if ($summary.reference) { $summary.reference } else { $report }
    $suitePath = (Resolve-Path -LiteralPath (Join-Path $source "assemblies/$suite")).Path
    $suitePaths += $suitePath
    foreach ($item in $summary.upstreamSha256.psobject.Properties) {
        $dll = Join-Path $suitePath $item.Name
        $actual = (Get-FileHash -LiteralPath $dll).Hash
        if ($actual -ne $item.Value -or ($inputHashes.Contains($item.Name) -and $inputHashes[$item.Name] -ne $actual)) { throw "Input DLL mismatch for $dll." }
        $inputHashes[$item.Name] = $actual
    }
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = Join-Path $cache 'upstream.zip'
if ((Get-FileHash -LiteralPath $zip).Hash -ne 'BA4F7CC7F5E7E2AEB0D1176CB02D51928FF4159268468AD59EDF880A08584F3B') { throw 'Unexpected upstream archive.' }
$archive = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    foreach ($file in @($program,$assemblyInfo)) {
        $relative = [IO.Path]::GetRelativePath($upstream, $file).Replace('\','/')
        $stream = $archive.GetEntry("leanclr-$revision/$relative").Open()
        try { $expected = (Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
        if ((Get-FileHash -LiteralPath $file).Hash -ne $expected) { throw "Changed official input $relative." }
    }
} finally { $archive.Dispose() }

# leanrun requires a zero-argument entry. The original private Main(string[]) and all test discovery stay in Program.cs.
$bridge = Join-Path $output 'LeanEntry.cs'
@'
using System.Reflection;
internal static class LeanEntry
{
    public static void Run()
    {
        typeof(RunTests.Program).GetMethod("Main", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { new string[0] });
    }
}
'@ | Set-Content -LiteralPath $bridge -Encoding utf8
$version = (dotnet --version).Trim()
$sdkLine = dotnet --list-sdks | Where-Object { $_.StartsWith("$version [") } | Select-Object -First 1
if (!$sdkLine -or $sdkLine -notmatch '\[(?<path>.+)\]') { throw "Cannot find selected SDK $version." }
$csc = Join-Path $Matches.path "$version/Roslyn/bincore/csc.dll"
$assembly = Join-Path $output 'RunTests.dll'
$arguments = @('-nologo','-noconfig','-nostdlib+','-target:exe','-main:RunTests.Program','-deterministic+','-define:DEBUG;TRACE',"-out:$assembly")
foreach ($name in @('mscorlib','System','System.Core')) { $arguments += "-reference:$(Join-Path $refs "$name.dll")" }
foreach ($suitePath in $suitePaths) {
    $name = Split-Path $suitePath -Leaf
    $arguments += "-reference:$(Join-Path $suitePath "$name.dll")"
}
$arguments += "-reference:$(Join-Path $suitePaths[0] 'Common.dll')", $program, $assemblyInfo, $bridge
dotnet $csc @arguments
if ($LASTEXITCODE) { throw 'Compiling the official RunTests program failed.' }

$start = [Diagnostics.ProcessStartInfo]::new($official)
$start.WorkingDirectory = $output
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.RedirectStandardInput = $start.RedirectStandardOutput = $start.RedirectStandardError = $true
foreach ($dir in @($output) + $suitePaths + @($refs)) { $start.ArgumentList.Add('-l'); $start.ArgumentList.Add($dir) }
foreach ($arg in @('-e','LeanEntry::Run','RunTests')) { $start.ArgumentList.Add($arg) }
$process = [Diagnostics.Process]::Start($start)
try {
    $process.StandardInput.Close()
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    $timeout = !$process.WaitForExit(180000)
    if ($timeout) { $process.Kill($true); $process.WaitForExit() }
    $rawOut = $stdout.GetAwaiter().GetResult()
    $rawError = $stderr.GetAwaiter().GetResult()
    $exitCode = $process.ExitCode
} finally { $process.Dispose() }
[IO.File]::WriteAllText((Join-Path $output 'stdout.log'), $rawOut)
[IO.File]::WriteAllText((Join-Path $output 'stderr.log'), $rawError)
$log = $rawOut + "`n" + $rawError
$summaryLine = [regex]::Match($log, '(?m)^(?:\[SUMMARY\]|UnitTest failed\.) total=(\d+), passed=(\d+), failed=(\d+)\s*$')
$failures = @([regex]::Matches($log, '(?m)^\[FAIL\] (.*?) - ([^\r\n]*)') | ForEach-Object {
    [ordered]@{ method = $_.Groups[1].Value; detail = $_.Groups[2].Value }
})
$result = [ordered]@{
    revision = $revision
    host = [Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier
    composition = 'MONO/NATIVE/SINGLE'
    detachedConsole = $true
    cliSha256 = (Get-FileHash -LiteralPath $official).Hash
    upstreamProgramSha256 = (Get-FileHash -LiteralPath $program).Hash
    inputSha256 = $inputHashes
    timeout = $timeout
    exitCode = $exitCode
    officialSummary = $summaryLine.Value.Trim()
    failures = $failures
}
$result | ConvertTo-Json -Depth 5 | Set-Content -Encoding utf8 -LiteralPath (Join-Path $output 'summary.json')
if ($timeout -or $exitCode -ne 0 -or !$summaryLine.Success) { throw "Official runner did not complete. See $output." }
$total = [int]$summaryLine.Groups[1].Value
$passed = [int]$summaryLine.Groups[2].Value
$failed = [int]$summaryLine.Groups[3].Value
if ($total -ne $passed + $failed -or $failures.Count -ne $failed) { throw 'Official summary and recorded failures disagree.' }
Write-Host "$($result.officialSummary) (process exit $exitCode)"
