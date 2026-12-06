param([string]$FrozenRunner)

$ErrorActionPreference = 'Stop'
$oracle = Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj'
dotnet build (Join-Path $PSScriptRoot 'FrameworkMemberReflection.csproj') -c Release --nologo
if ($LASTEXITCODE) { throw 'Could not build the framework member fixture.' }
dotnet build $oracle -c Release --nologo
if ($LASTEXITCODE) { throw 'Could not build the source Wind runner.' }

$fixture = (Resolve-Path (Join-Path $PSScriptRoot 'bin/Release/net10.0/FrameworkMemberReflection.dll')).Path
$runner = (Resolve-Path (Join-Path $PSScriptRoot '../CoreClrOracle/bin/Release/net10.0/WindRunner.dll')).Path
if ($FrozenRunner) { $FrozenRunner = (Resolve-Path -LiteralPath $FrozenRunner).Path }

function Invoke-Probe([string[]]$Arguments) {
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
            throw "Probe timed out ($($Arguments[-1]))."
        }
        @{
            Exit = $process.ExitCode
            Output = $stdout.GetAwaiter().GetResult().Trim()
            Error = $stderr.GetAwaiter().GetResult().Trim()
        }
    }
    finally { $process.Dispose() }
}

foreach ($case in 'Properties', 'Fields', 'Events', 'ClosedAndInherited', 'MemberKinds', 'ReflectedOpCode') {
    $clr = Invoke-Probe @($fixture, $case)
    $wind = Invoke-Probe @($runner, $fixture, 'Cases', $case, 'default')
    if ($clr.Exit -ne 0 -or $wind.Exit -ne 0 -or $clr.Output -cne $wind.Output) {
        throw "Mismatch for $case.`nCLR [$($clr.Exit)] $($clr.Output)`n$($clr.Error)`nWind [$($wind.Exit)] $($wind.Output)`n$($wind.Error)"
    }
    Write-Output "$case matched CoreCLR. $($wind.Output -replace '\r?\n', ' | ')"
    if ($FrozenRunner) {
        $frozen = Invoke-Probe @($FrozenRunner, $fixture, 'Cases', $case, 'default')
        if ($frozen.Exit -eq 0 -and $frozen.Output -ceq $clr.Output) { throw "$case did not reproduce the gap." }
        $diagnostic = $frozen.Error -split '\r?\n' | Where-Object { $_.Contains('--->') } | Select-Object -First 1
        Write-Output "Frozen runner differed for $case. $("$diagnostic".Trim())"
    }
}

$denied = [ordered]@{
    UnboundProperty = 'Unsupported mod call ''System.Int32 System.Environment::get_ProcessorCount()'''
    UnboundInstanceField = 'Unsupported framework field ''System.Int32 System.String::_stringLength'''
    UnboundStaticField = 'Unsupported framework field ''System.Reflection.Emit.OpCode System.Reflection.Emit.OpCodes::Prefix7'''
    UnboundEvent = 'System.AppDomain::add_ProcessExit'
}
foreach ($case in $denied.Keys) {
    $clr = Invoke-Probe @($fixture, $case)
    $wind = Invoke-Probe @($runner, $fixture, 'Cases', $case, 'default')
    if ($clr.Exit -ne 0 -or $wind.Exit -eq 0 -or !$wind.Error.Contains($denied[$case]) -or $wind.Output) {
        throw "Unexpected dispatch for $case.`nCLR [$($clr.Exit)] $($clr.Output)`n$($clr.Error)`nWind [$($wind.Exit)] $($wind.Output)`n$($wind.Error)"
    }
    Write-Output "$case reached the existing dispatch restriction."
}
