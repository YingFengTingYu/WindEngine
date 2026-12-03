param([string]$ReferenceReport, [string]$FixtureRoot, [string]$OutputDirectory,
    [ValidateRange(1,120)][int]$TimeoutSeconds = 12)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$FixtureRoot) { $FixtureRoot = Join-Path $repo 'artifacts/coreclr-contracts' }
$root = (Resolve-Path -LiteralPath $FixtureRoot).Path
if (!$ReferenceReport) { $ReferenceReport = Join-Path $root 'script-replay/cases.jsonl' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root 'official-coreclr-oracle' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$revision = '9a8ce810b75da72cc0c0e55c2c21480f9287c64c'
$archive = Join-Path $root "archives/leanclr-$revision"
$bcl = Join-Path $archive 'out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0'
$cli = Join-Path $root 'archives/coreclr-runner/bin/leanrun.exe'
$nkg = Join-Path $root 'NkgDependencies'
$cases = @(Get-Content -LiteralPath $ReferenceReport | ConvertFrom-Json)
$unique = @($cases | Group-Object suite,type,method)
if ($cases.Count -ne 153 -or $unique.Count -ne $cases.Count) { throw 'Expected all 153 distinct source entries.' }
$corelib = Join-Path $bcl 'System.Private.CoreLib.dll'
$bclVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($corelib).ProductVersion
if (!$bclVersion.StartsWith('10.0.8', [StringComparison]::Ordinal)) { throw "Unexpected official BCL $bclVersion." }
$hashes = [ordered]@{}
$inputs = @{}
foreach ($suite in ($cases | Group-Object suite)) {
    $name = 'ManagedNet10.' + $suite.Name
    $dll = Join-Path $root "$($suite.Name)/$name.dll"
    $actual = (Get-FileHash -LiteralPath $dll).Hash
    if ($suite.Group.Where({$_.sha256 -ne $actual}).Count) { throw "Test DLL differs from the reference report: $name." }
    $hashes[$name] = $actual
    $inputs[$suite.Name] = $dll
}
$dependencies = [ordered]@{}
foreach ($item in (Get-ChildItem -LiteralPath $nkg -File -Filter '*.dll' | Sort-Object Name)) {
    $dependencies[$item.Name] = (Get-FileHash -LiteralPath $item.FullName).Hash
}
if ($dependencies.Count -ne 8) { throw 'The full NKG fixture needs its eight workload DLLs.' }
$rows = [Collections.Generic.List[object]]::new()
$journal = [IO.File]::CreateText((Join-Path $out 'cases.jsonl'))
try {
    foreach ($case in $cases) {
        $key = "$($case.suite).$($case.type).$($case.method)"
        $entry = "$($case.type)::$($case.method)"
        $row = [ordered]@{suite=$case.suite;type=$case.type;method=$case.method;status='';exit=$null;ms=$null;
            detail=$null;diagnostic=$null;referenceOutcome=$case.outcome;desktop=$case.clr;wind=$case.vm}
        if ($case.lifecycle) {
            $row.status='host-required'; $row.detail='Initialize, tick twice, then shutdown requires the lifecycle host.'
        } elseif ($case.method -eq 'RunHostingWebDebugStartSmoke') {
            $row.status='external-service'; $row.detail='Starts a real loopback HTTP listener.'
        } elseif ($case.method -eq 'TestVarargsRejected') {
            $row.status='vm-only'; $row.detail='Writes a fabricated nonzero native ArgIterator cookie; the reference matrix executes this entry only inside Wind.'
        } else {
            $folder = [IO.Directory]::CreateDirectory((Join-Path $out "workers/$key")).FullName
            $dll = $inputs[$case.suite]
            $start = [Diagnostics.ProcessStartInfo]::new($cli)
            $start.WorkingDirectory = $folder
            $start.UseShellExecute = $false
            $start.CreateNoWindow = $true
            $start.RedirectStandardInput = $start.RedirectStandardOutput = $start.RedirectStandardError = $true
            $dirs = @((Split-Path $dll))
            if ($case.suite -eq 'NkgSmoke') { $dirs += $nkg }
            $dirs += $bcl
            foreach ($dir in $dirs) { $start.ArgumentList.Add('-l'); $start.ArgumentList.Add($dir) }
            foreach ($arg in @('-e',$entry,[IO.Path]::GetFileNameWithoutExtension($dll))) { $start.ArgumentList.Add($arg) }
            $watch = [Diagnostics.Stopwatch]::StartNew()
            $process = [Diagnostics.Process]::Start($start)
            try {
                $process.StandardInput.Close()
                $stdout = $process.StandardOutput.ReadToEndAsync()
                $stderr = $process.StandardError.ReadToEndAsync()
                $timeout = !$process.WaitForExit($TimeoutSeconds * 1000)
                if ($timeout) { $process.Kill($true); $process.WaitForExit() }
                $raw = $stdout.GetAwaiter().GetResult()
                $err = $stderr.GetAwaiter().GetResult()
                $row.exit = $process.ExitCode
            } finally { $watch.Stop(); $process.Dispose() }
            $row.ms = $watch.ElapsedMilliseconds
            [IO.File]::WriteAllText((Join-Path $folder 'stdout.log'), $raw)
            [IO.File]::WriteAllText((Join-Path $folder 'stderr.log'), $err)
            $log = $raw + "`n" + $err
            $row.status = if ($timeout) { 'timeout' } elseif ($row.exit -eq 0 -and $raw -match '(?m)^ok!\r?$') { 'pass' }
                elseif ($log -match 'Failed to invoke entry method|Invocation failed') { 'guest-failed' }
                elseif ($row.exit -lt -1) { 'process-fault' } else { 'cli-error' }
            if ($row.status -ne 'pass') {
                $detail = [regex]::Match($log,'(?m)^\s*((?:System|ManagedNet10|NKGGameFramework|OdinSerializer)\.[\w.]*Exception(?::[^\r\n]*)?)')
                $row.detail = if ($detail.Success) { $detail.Groups[1].Value } else { ($log.Trim() -split '\r?\n' | Select-Object -First 3) -join ' | ' }
                $row.diagnostic = $log -split '\r?\n' | Where-Object { $_.StartsWith('LeanCLR:', [StringComparison]::Ordinal) } | Select-Object -First 1
            }
        }
        $journal.WriteLine(($row | ConvertTo-Json -Compress))
        $journal.Flush()
        $rows.Add([pscustomobject]$row)
    }
} finally { $journal.Dispose() }
$outcomes = [ordered]@{}
foreach ($group in ($rows | Group-Object status)) { $outcomes[$group.Name] = $group.Count }
$evidence = [ordered]@{revision=$revision; bclVersion=$bclVersion; cliSha256=(Get-FileHash $cli).Hash; coreLibSha256=(Get-FileHash $corelib).Hash;
    referenceReportSha256=(Get-FileHash $ReferenceReport).Hash; fixtureDlls=$hashes; nkgDlls=$dependencies; host=[Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier;
    detachedConsole=$true; timeoutSeconds=$TimeoutSeconds; entries=$rows.Count; outcomes=$outcomes}
$evidence | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $out 'summary.json') -Encoding utf8
$rows | Export-Csv -Delimiter "`t" -NoTypeInformation -LiteralPath (Join-Path $out 'comparison.tsv') -Encoding utf8
$rows | Select-Object suite,type,method,status,exit,ms,detail,diagnostic,referenceOutcome |
    Export-Csv -Delimiter "`t" -NoTypeInformation -LiteralPath (Join-Path $out 'upstream-results.tsv') -Encoding utf8
$rows | Where-Object { $null -ne $_.exit } | ForEach-Object {
    $folder = Join-Path $out "workers/$($_.suite).$($_.type).$($_.method)"
    [ordered]@{suite=$_.suite;type=$_.type;method=$_.method;
        stdout=[IO.File]::ReadAllText((Join-Path $folder 'stdout.log'));
        stderr=[IO.File]::ReadAllText((Join-Path $folder 'stderr.log'))} | ConvertTo-Json -Compress
} | Set-Content -LiteralPath (Join-Path $out 'upstream-output.jsonl') -Encoding utf8
$evidence.outcomes | ConvertTo-Json -Compress
