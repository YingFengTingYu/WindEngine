param([string]$OutputDirectory, [string]$FrozenRunner, [switch]$CompareLeanClr)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/module-global-members' }
$output = (New-Item -Type Directory -Force $OutputDirectory).FullName
$sdkArtifacts = Join-Path $repo 'artifacts/assembly-sdk-win-x64'
$frozenDefault = Join-Path $sdkArtifacts 'assembly-tests/sdk/bin/WindRunner/release/WindRunner.dll'
if (!$FrozenRunner -and (Test-Path -LiteralPath $frozenDefault)) { $FrozenRunner = $frozenDefault }
if ($FrozenRunner) {
    $FrozenRunner = (Resolve-Path -LiteralPath $FrozenRunner).Path
    $version = (Get-Content (Join-Path $sdkArtifacts 'version.txt') -Raw).Trim()
    $deps = Get-Content ([IO.Path]::ChangeExtension($FrozenRunner, '.deps.json')) -Raw | ConvertFrom-Json
    if (!$deps.libraries.PSObject.Properties["WindEngine.Mod.DotNet/$version"]) {
        throw "The frozen runner must reference WindEngine.Mod.DotNet/$version."
    }
}

$desktop = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
$sdkVersion = (dotnet --version).Trim()
$sdk = dotnet --list-sdks | Where-Object { $_.StartsWith("$sdkVersion [") } | Select-Object -First 1
if ($sdk -notmatch '\[(.+)\]$') { throw "Could not locate SDK $sdkVersion." }
$csc = Join-Path $Matches[1] "$sdkVersion/Roslyn/bincore/csc.dll"
$fixture = Join-Path $output 'GlobalFixture.dll'
$probe = Join-Path $output 'Probe.dll'
& (Join-Path $desktop 'ilasm.exe') /dll "/output:$fixture" (Join-Path $PSScriptRoot 'GlobalFixture.il') > (Join-Path $output 'ilasm.log')
if ($LASTEXITCODE) { throw 'Could not assemble the global-member fixture.' }
dotnet $csc /nologo /noconfig /nostdlib /optimize+ /target:exe "/r:$desktop/mscorlib.dll" "/r:$fixture" "/out:$probe" (Join-Path $PSScriptRoot 'Probe.cs')
if ($LASTEXITCODE) { throw 'Could not compile the fixture probe.' }
Set-Content (Join-Path $output 'Probe.runtimeconfig.json') `
    '{"runtimeOptions":{"tfm":"net10.0","rollForward":"Disable","framework":{"name":"Microsoft.NETCore.App","version":"10.0.15"}}}'

$build = Join-Path $output 'source'
dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') -c Release --artifacts-path $build --nologo -v:q
if ($LASTEXITCODE) { throw 'Could not build the source runner.' }
$runner = Join-Path $build 'bin/WindRunner/release/WindRunner.dll'
$dotnet = (Get-Command dotnet).Source
if ($CompareLeanClr) {
    $cache = Join-Path $repo 'artifacts/leanclr-conformance'
    $lean = Join-Path $cache 'official-cli/build/bin/leanrun.exe'
    $monoBcl = Join-Path $cache 'source/leanclr-71e023be66f17e98f649c5316903b861a5f852bd/src/libraries/mono-4.5'
    if (!(Test-Path $lean) -or !(Test-Path $monoBcl)) {
        throw 'Build the pinned LeanCLR with Conformance/OfficialCli/compare.ps1 first.'
    }
}

function Invoke-Probe([string]$Executable, [string[]]$Arguments, [string]$LogName) {
    $start = [Diagnostics.ProcessStartInfo]::new($Executable)
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.UseShellExecute = $false
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if (!$process.WaitForExit(20000)) {
            $process.Kill($true)
            $process.WaitForExit()
            throw "Probe $LogName timed out."
        }
        $text = $stdout.GetAwaiter().GetResult().Trim() -replace '\r\n', "`n"
        $errorText = $stderr.GetAwaiter().GetResult().Trim()
        Set-Content (Join-Path $output "$LogName.log") $text
        Set-Content (Join-Path $output "$LogName.stderr.log") $errorText
        @{ Exit = $process.ExitCode; Output = $text; Error = $errorText }
    }
    finally { $process.Dispose() }
}

function Remove-LeanTrailer([string]$Output) {
    (($Output -split '\n' | Where-Object { $_ -notin 'ok!', [string][char]0xFEFF }) -join "`n").Trim()
}

foreach ($case in 'Enumeration', 'Binding', 'IdentityAndExecution', 'EmptyModule') {
    $clr = Invoke-Probe $dotnet @($probe, $case) "$case.clr"
    $wind = Invoke-Probe $dotnet @($runner, $probe, 'Probe', $case, 'default', $fixture) "$case.wind"
    if ($clr.Exit -ne 0 -or $wind.Exit -ne 0 -or $clr.Output -cne $wind.Output) {
        throw "CoreCLR mismatch for $case. See $output."
    }
    Write-Output "$case matched CoreCLR."
    if ($FrozenRunner) {
        $before = Invoke-Probe $dotnet @($FrozenRunner, $probe, 'Probe', $case, 'default', $fixture) "$case.frozen"
        if ($before.Exit -eq 0 -or $before.Error -notmatch "unavailable framework call 'System.Reflection.FieldInfo(?:\[\])? System.Reflection.Module::GetField") {
            throw "The frozen runner did not reproduce the Module API gap for $case. See $output."
        }
        Write-Output "$case reproduced the frozen validation failure."
    }
    if ($CompareLeanClr) {
        $official = Invoke-Probe $lean @('-l', $output, '-l', $monoBcl, '-e', "Probe::$case", 'Probe') "$case.lean"
        $legacy = Invoke-Probe $dotnet @($runner, $probe, 'Probe', $case, 'mono', $fixture) "$case.mono"
        if ($official.Exit -ne 0 -or $legacy.Exit -ne 0 -or (Remove-LeanTrailer $official.Output) -cne $legacy.Output) {
            throw "LeanCLR mismatch for $case. See $output."
        }
        Write-Output "$case matched pinned LeanCLR under the Mono profile."
    }
}

$clr = Invoke-Probe $dotnet @($probe, 'RvaData') 'RvaData.clr'
$wind = Invoke-Probe $dotnet @($runner, $probe, 'Probe', 'RvaData', 'default', $fixture) 'RvaData.wind'
if ($clr.Exit -ne 0 -or $wind.Exit -ne 0 -or $clr.Output -cne $wind.Output) {
    throw "FieldRVA reads differed from CoreCLR. See $output."
}
Write-Output 'RvaData matched CoreCLR across reflection, IL and array initialization.'
if ($CompareLeanClr) {
    $official = Invoke-Probe $lean @('-l', $output, '-l', $monoBcl, '-e', 'Probe::RvaData', 'Probe') 'RvaData.lean'
    if ($official.Exit -ne 0 -or (Remove-LeanTrailer $official.Output) -ceq $clr.Output) {
        throw "Pinned LeanCLR did not reproduce the FieldRVA discrepancy. See $output."
    }
    Write-Output 'Pinned LeanCLR differed from CoreCLR on FieldRVA reads.'
}
# Desktop writes to this fixture's image data can fail inside the host runtime.
# The write case runs twice in a single WindEngine process with two independent mod sessions.
$wind = Invoke-Probe $dotnet @($runner, $probe, 'Probe', 'RvaWrites', 'default', $fixture, '--repeat') 'RvaWrites.wind'
$written = '23', '31', '31', '31', '31', '37', '37', '41', '41', '41', '41', '29', 'read-only'
if ($wind.Exit -ne 0 -or $wind.Output -cne (($written + $written) -join "`n")) {
    throw "FieldRVA writes did not share storage within each session. See $output."
}
Write-Output 'RvaWrites shared storage within each session and preserved the original data for the next session.'

$clr = Invoke-Probe $dotnet @($probe, 'RestrictedInvocation') 'RestrictedInvocation.clr'
$wind = Invoke-Probe $dotnet @($runner, $probe, 'Probe', 'RestrictedInvocation', 'default', $fixture) 'RestrictedInvocation.wind'
if ($clr.Exit -ne 0 -or $wind.Exit -eq 0 -or !$wind.Error.Contains("Unsupported mod call 'System.Int32 System.Environment::get_ProcessorCount()'")) {
    throw "The restricted invocation did not reach the expected dispatch boundary. See $output."
}
Write-Output 'RestrictedInvocation reached the existing dispatch restriction.'
