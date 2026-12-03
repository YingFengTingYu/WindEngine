param(
    [string]$OutputDirectory,
    [string]$FrozenRunner,
    [switch]$CompareLeanClr
)

$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-default-binder' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdk = Join-Path $out 'sdk'
$dotnet = (Get-Command dotnet).Source
$flags = @('--artifacts-path', $sdk, '-c', 'Release', '-m:1', '--nologo', '-v:q')
& $dotnet build (Join-Path $PSScriptRoot 'DefaultBinder.csproj') @flags
if ($LASTEXITCODE) { throw 'Default Binder fixture build failed.' }
& $dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') @flags
if ($LASTEXITCODE) { throw 'Wind runner build failed.' }
$runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
if ($FrozenRunner) { $FrozenRunner = (Resolve-Path -LiteralPath $FrozenRunner).Path }

if ($CompareLeanClr) {
    $baseline = Get-Content (Join-Path $PSScriptRoot '../CoreClrOracle/upstream-baseline.json') -Raw | ConvertFrom-Json
    $archives = Join-Path $repo 'artifacts/coreclr-contracts/archives'
    $lean = Join-Path $archives 'coreclr-runner/bin/leanrun.exe'
    $bcl = Join-Path $archives "leanclr-$($baseline.revision)/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0"
    if ((Get-FileHash $lean).Hash -ne $baseline.cliSha256 -or
        (Get-FileHash (Join-Path $bcl 'System.Private.CoreLib.dll')).Hash -ne $baseline.coreLibSha256) {
        throw 'Unexpected LeanCLR CLI or CoreLib.'
    }
}

function Invoke-Probe([string]$program, [string[]]$arguments, [string]$name) {
    $start = [Diagnostics.ProcessStartInfo]::new($program)
    $start.WorkingDirectory = $out
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($argument in $arguments) { $start.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if (!$process.WaitForExit(12000)) {
            $process.Kill($true)
            throw "Timed out running $name."
        }
        $output = $stdout.GetAwaiter().GetResult()
        $errors = $stderr.GetAwaiter().GetResult()
        [IO.File]::WriteAllText((Join-Path $out "$name.stdout.log"), $output)
        [IO.File]::WriteAllText((Join-Path $out "$name.stderr.log"), $errors)
        @{ exit = $process.ExitCode; output = $output.TrimEnd(); errors = $errors }
    }
    finally { $process.Dispose() }
}

$cases = @('Identity', 'MethodChoices', 'BindValues', 'OptionalValues', 'BindNamedValues',
    'ParamArrayChoices', 'FieldChoices', 'PropertyChoices')
$errors = [Collections.Generic.List[string]]::new()
$results = foreach ($target in 'net10.0', 'net11.0') {
    $guest = Join-Path $sdk "bin/DefaultBinder/release_$target/DefaultBinder.dll"
    $guestHash = (Get-FileHash $guest).Hash
    foreach ($case in $cases) {
        $desktop = Invoke-Probe $dotnet @($guest, $case) "$target.$case.desktop"
        $arguments = @($guest, 'DefaultBinderCases', $case, 'default')
        $wind = Invoke-Probe $dotnet (@($runner) + $arguments) "$target.$case.wind"
        $row = [ordered]@{
            target = $target; case = $case; guestSha256 = $guestHash
            observations = @($desktop.output -split '\r?\n').Count
            windMatched = !$desktop.exit -and $desktop.output -and !$wind.exit -and $desktop.output -ceq $wind.output
        }
        if (!$row.windMatched) { $errors.Add("$target/$case does not match desktop CLR") }
        if ($FrozenRunner) {
            $frozen = Invoke-Probe $dotnet (@($FrozenRunner) + $arguments) "$target.$case.frozen"
            $row.frozenReproduced = $frozen.exit -ne 0 -and
                $frozen.errors.Contains("Unsupported mod call 'System.Reflection.Binder System.Type::get_DefaultBinder()'")
            if (!$row.frozenReproduced) { $errors.Add("$target/$case did not reproduce the frozen failure") }
        }
        if ($CompareLeanClr -and $target -eq 'net10.0') {
            $upstream = Invoke-Probe $lean @('-l', (Split-Path $guest), '-l', $bcl,
                '-e', "DefaultBinderCases::$case", 'DefaultBinder') "$target.$case.lean"
            if ($case -eq 'ParamArrayChoices') {
                $row.leanMatched = $false
                $row.leanKnownDifference = $upstream.exit -ne 0 -and $upstream.errors.Contains('System.ArgumentNullException')
                if (!$row.leanKnownDifference) { $errors.Add("$case changed in the pinned LeanCLR baseline") }
            }
            else {
                $row.leanMatched = !$upstream.exit -and $upstream.output -ceq ($desktop.output + [Environment]::NewLine + 'ok!')
                if (!$row.leanMatched) { $errors.Add("$case does not match pinned LeanCLR") }
            }
        }
        [pscustomobject]$row
    }
}

$report = [ordered]@{
    windSha256 = (Get-FileHash (Join-Path (Split-Path $runner) 'WindEngine.Mod.DotNet.dll')).Hash
    cases = @($results)
}
if ($FrozenRunner) {
    $report.frozenSha256 = (Get-FileHash (Join-Path (Split-Path $FrozenRunner) 'WindEngine.Mod.DotNet.dll')).Hash
}
if ($CompareLeanClr) { $report.leanClrRevision = $baseline.revision }
$report | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $out 'comparison.json')
if ($errors.Count) { throw (($errors -join [Environment]::NewLine) + [Environment]::NewLine + "See $out.") }
Write-Output "$($results.Count) Default Binder cases matched desktop CLR. See $out/comparison.json."
