param([string]$OutputDirectory, [string]$FrozenRunner)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-binder-lookup' }
$output = (New-Item -ItemType Directory -Force $OutputDirectory).FullName
if ($FrozenRunner) { $FrozenRunner = (Resolve-Path -LiteralPath $FrozenRunner).Path }

$globals = Join-Path $output 'BinderLookupGlobals.dll'
$ilasm = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/ilasm.exe'
& $ilasm /dll "/output:$globals" (Join-Path $PSScriptRoot 'Globals.il') > (Join-Path $output 'ilasm.log')
if ($LASTEXITCODE) { throw 'Could not assemble module globals.' }

$probeBuild = Join-Path $output 'probe'
dotnet build (Join-Path $PSScriptRoot 'BinderLookup.csproj') "-p:BinderLookupGlobals=$globals" -c Release --artifacts-path $probeBuild --nologo -v:q
if ($LASTEXITCODE) { throw 'Could not build the lookup fixture.' }

$runnerBuild = Join-Path $output 'source'
dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') -c Release --artifacts-path $runnerBuild --nologo -v:q
if ($LASTEXITCODE) { throw 'Could not build the source runner.' }
$runner = Join-Path $runnerBuild 'bin/WindRunner/release/WindRunner.dll'

function Invoke-Probe([string[]]$Arguments, [string]$LogName) {
    $start = [Diagnostics.ProcessStartInfo]::new((Get-Command dotnet).Source)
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
        $errors = $stderr.GetAwaiter().GetResult().Trim()
        Set-Content (Join-Path $output "$LogName.log") $text
        Set-Content (Join-Path $output "$LogName.stderr.log") $errors
        @{ Exit = $process.ExitCode; Output = $text; Error = $errors }
    }
    finally { $process.Dispose() }
}

foreach ($framework in 'net10.0', 'net11.0') {
    $fixture = Join-Path $probeBuild "bin/BinderLookup/release_$framework/BinderLookup.dll"
    foreach ($case in 'Methods', 'Constructors', 'Properties', 'Modules', 'Framework', 'Exceptions', 'DefaultLookup') {
        $clr = Invoke-Probe @($fixture, $case) "$framework.$case.clr"
        $wind = Invoke-Probe @($runner, $fixture, 'Cases', $case, 'default', $globals) "$framework.$case.wind"
        if ($clr.Exit -ne 0 -or $wind.Exit -ne 0 -or $clr.Output -cne $wind.Output) {
            throw "CoreCLR mismatch for $framework $case. See $output."
        }
        Write-Output "$framework $case matched CoreCLR."
        if ($FrozenRunner) {
            $sdk = Invoke-Probe @($FrozenRunner, $fixture, 'Cases', $case, 'default', $globals) "$framework.$case.sdk"
            $missingCall = if ($case -eq 'DefaultLookup') { 'System.Reflection.Binder System.Type::get_DefaultBinder()' }
                else { 'System.Void System.Reflection.Binder::.ctor()' }
            if ($sdk.Exit -eq 0 -or !$sdk.Error.Contains("Unsupported mod call '$missingCall'")) {
                throw "The published runner did not reproduce the Binder gap for $framework $case. See $output."
            }
            Write-Output "$framework $case reproduced the published runner failure."
        }
    }

    $clr = Invoke-Probe @($fixture, 'Restricted') "$framework.Restricted.clr"
    $wind = Invoke-Probe @($runner, $fixture, 'Cases', 'Restricted', 'default', $globals) "$framework.Restricted.wind"
    $marker = "`ninvoked"
    $denial = 'Unsupported mod call ''System.String System.Environment::ExpandEnvironmentVariables(System.String)'''
    if ($clr.Exit -ne 0 -or !$clr.Output.EndsWith($marker) -or $wind.Exit -eq 0 -or
        !$wind.Error.Contains($denial) -or $wind.Output -cne $clr.Output.Substring(0, $clr.Output.Length - $marker.Length)) {
        throw "Unexpected dispatch for $framework Restricted. See $output."
    }
    Write-Output "$framework Restricted reached the existing dispatch restriction."
}
