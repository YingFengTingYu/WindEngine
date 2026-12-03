param([string]$OutputDirectory, [string]$Runner)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-module-handles' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdk = Join-Path $out 'sdk'
$flags = @('--artifacts-path', $sdk, '-c', 'Release', '-m:1', '--nologo', '-v:q')
dotnet build (Join-Path $PSScriptRoot 'ModuleHandles.csproj') @flags
if ($LASTEXITCODE) { throw 'Could not build the module handle fixture.' }
if (!$Runner) {
    dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') @flags
    if ($LASTEXITCODE) { throw 'Could not build the Wind runner.' }
    $Runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
}
$Runner = (Resolve-Path -LiteralPath $Runner).Path
$guest = Join-Path $sdk 'bin/ModuleHandles/release/ModuleHandles.dll'
$dependency = Join-Path (Split-Path $guest) 'ModuleDependency.dll'
$type = 'ModuleHandleCases'
$cases = @(dotnet $Runner --selectors $guest $type | Where-Object { $_ -cne 'BlockedFrameworkExecution' })
if ($LASTEXITCODE -or !$cases.Count) { throw 'Could not discover the module handle cases.' }

$results = foreach ($case in $cases) {
    $logs = Join-Path $out $case
    $clr = @(dotnet $guest $case 2>"$logs.clr.stderr.log")
    $clrExit = $LASTEXITCODE
    $wind = @(dotnet $Runner $guest $type $case default $dependency 2>"$logs.wind.stderr.log")
    $windExit = $LASTEXITCODE
    [IO.File]::WriteAllLines("$logs.clr.stdout.log", [string[]]$clr)
    [IO.File]::WriteAllLines("$logs.wind.stdout.log", [string[]]$wind)
    [ordered]@{
        case = $case
        clrExit = $clrExit
        windExit = $windExit
        observations = $clr.Count
        matched = $clrExit -eq 0 -and $windExit -eq 0 -and $clr.Count -gt 0 -and
            ($wind -join "`n") -ceq ($clr -join "`n")
    }
}

$policyLogs = Join-Path $out 'BlockedFrameworkExecution.wind'
$policy = @(dotnet $Runner $guest $type 'BlockedFrameworkExecution' default $dependency 2>"$policyLogs.stderr.log")
$policyExit = $LASTEXITCODE
[IO.File]::WriteAllLines("$policyLogs.stdout.log", [string[]]$policy)
$policyBlocked = $policyExit -ne 0 -and ($policy -join "`n") -ceq 'resolved=Exists' -and
    (Select-String -LiteralPath "$policyLogs.stderr.log" -SimpleMatch "Unsupported mod call 'System.Boolean System.IO.File::Exists(System.String)'")

[ordered]@{
    guestSha256 = (Get-FileHash -LiteralPath $guest).Hash
    dependencySha256 = (Get-FileHash -LiteralPath $dependency).Hash
    backendSha256 = (Get-FileHash -LiteralPath (Join-Path (Split-Path $Runner) 'WindEngine.Mod.DotNet.dll')).Hash
    cases = $results
    frameworkCallBlocked = [bool]$policyBlocked
} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $out 'comparison.json')
$failed = @($results | Where-Object { !$_.matched } | ForEach-Object { $_.case })
if ($failed.Count) { throw "CoreCLR and Wind differed in $($failed -join ', '). See $out." }
if (!$policyBlocked) { throw "The framework token execution guard did not produce the expected result. See $out." }
$observations = ($results | ForEach-Object { $_.observations } | Measure-Object -Sum).Sum
Write-Output "Wind and CoreCLR matched all $observations module handle observations across $($results.Count) cases."
Write-Output 'Wind resolved a framework file API token and rejected the call with the package filesystem profile disabled.'
