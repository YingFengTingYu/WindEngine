#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string] $ExpressionLibrary,
    [Parameter(Mandatory)][string] $ClrHost,
    [string] $Runner,
    [string] $ProbePlayer,
    [string] $OutputDirectory = "$PSScriptRoot/../../../../artifacts/dlr-next/interpreter",
    [string] $SourceDirectory,
    [string] $LightExceptionProfile = 'dlr-suite',
    [ValidateSet('PopTest', 'RunTests', 'IronPython2_Gh563')]
    [string[]] $Cases = @('PopTest', 'IronPython2_Gh563', 'RunTests')
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$output = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$expressionPath = (Resolve-Path -LiteralPath $ExpressionLibrary).Path
$expressionIdentity = [Reflection.AssemblyName]::GetAssemblyName($expressionPath)
if ($expressionIdentity.Name -ne 'System.Linq.Expressions' -or $expressionIdentity.Version.Major -ne 8) {
    throw 'Supply System.Linq.Expressions.dll from the .NET 8 desktop runtime.'
}
$revision = '7e887d9848dbfeca268814aeb237c83dc1244c8a'
$sources = [ordered]@{
    'InterpreterTest.cs' = '207BCC7FB776EE8F1F92C2D16E711AC58B9F9C76619C0E28CA717585213B466D'
    'LightExceptionTests.cs' = '69486D6709965B687130C8B36BF7DEC18F545E7A4C99F56730F2BB769547A154'
}

$fetch = !$SourceDirectory
if ($fetch) { $SourceDirectory = [IO.Directory]::CreateDirectory((Join-Path $output 'upstream')).FullName }
$source = (Resolve-Path -LiteralPath $SourceDirectory).Path
foreach ($name in $sources.Keys) {
    $path = Join-Path $source $name
    if ($fetch -and !(Test-Path -LiteralPath $path)) {
        $url = "https://raw.githubusercontent.com/IronLanguages/dlr/$revision/Tests/Microsoft.Dynamic.Test/$name"
        Invoke-WebRequest $url -OutFile $path
    }
    if ((Get-FileHash -LiteralPath $path).Hash -ne $sources[$name]) { throw "Unexpected source hash for $path." }
}

$sdk = Join-Path $output 'sdk'
dotnet build (Join-Path $PSScriptRoot 'DlrInterpreterTests.csproj') -c Release --artifacts-path $sdk --nologo -v:q "-p:DlrTestSource=$source"
if ($LASTEXITCODE) { throw 'Could not build the DLR interpreter guest.' }
if (!$Runner) {
    dotnet build (Join-Path $PSScriptRoot '../../CoreClrOracle/WindRunner.csproj') -c Release --artifacts-path $sdk --nologo -v:q
    if ($LASTEXITCODE) { throw 'Could not build the Wind runner.' }
    $Runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
}
$runnerPath = (Resolve-Path -LiteralPath $Runner).Path
$guest = Join-Path $sdk 'bin/DlrInterpreterTests/release/DlrInterpreterTests.dll'
$dependencies = @('Microsoft.Dynamic', 'Microsoft.Scripting', 'Microsoft.Scripting.Metadata') |
    ForEach-Object { Join-Path (Split-Path $guest) "$_.dll" }

$player = $null
if ($ProbePlayer) {
    $ProbePlayer = (Resolve-Path -LiteralPath $ProbePlayer).Path
    $info = & $ProbePlayer --probe-info
    if ($LASTEXITCODE -or $info -cnotmatch '^X64 False ') { throw "Unexpected native probe player identity '$info'." }
    $player = [ordered]@{ path = $ProbePlayer; info = $info; sha256 = (Get-FileHash $ProbePlayer).Hash }
}

function Invoke-Case($HostCommand, [string[]] $Arguments, $LogPrefix) {
    $lines = @(& $HostCommand @Arguments 2>"$LogPrefix.stderr.log")
    $exit = $LASTEXITCODE
    [IO.File]::WriteAllLines("$LogPrefix.stdout.log", [string[]] $lines)
    @{ lines = $lines; exit = $exit }
}

$rows = foreach ($case in $Cases) {
    $log = Join-Path $output $case
    $clr = Invoke-Case $ClrHost @($guest, $case) "$log.clr"
    $row = [ordered]@{ case = $case; clrExit = $clr.exit; status = 'desktop-failed' }
    if (!$clr.exit -and $clr.lines -ceq 'SKIP Mono') {
        $row.status = 'desktop-skipped'
    }
    elseif (!$clr.exit -and $clr.lines[-1] -cmatch '^PASS ') {
        $profile = if ($case -eq 'PopTest') { 'gc-extended' } else { $LightExceptionProfile }
        $probeArgs = @($profile) + $dependencies + @('--library', $expressionPath)
        $windArgs = @($runnerPath, $guest, 'DlrInterpreterCases', $case) + $probeArgs
        $wind = Invoke-Case dotnet $windArgs "$log.wind"
        $row.profile = $profile
        $row.windExit = $wind.exit
        $row.status = if (!$wind.exit -and [Linq.Enumerable]::SequenceEqual([string[]] $clr.lines, [string[]] $wind.lines)) {
            'passed'
        } else {
            'wind-failed'
        }
        if ($ProbePlayer) {
            $adapter = "$log.Adapter.dll"
            & dotnet $runnerPath --emit-adapter $guest DlrInterpreterCases $case $adapter
            if ($LASTEXITCODE) { throw "Could not build a callback for $case." }
            $native = Invoke-Case $ProbePlayer (@('--probe', $guest, $adapter) + $probeArgs) "$log.native"
            $row.nativeExit = $native.exit
            $row.nativeMatched = !$native.exit -and [Linq.Enumerable]::SequenceEqual([string[]] $clr.lines, [string[]] $native.lines)
            if (!$row.nativeMatched -and $row.status -eq 'passed') { $row.status = 'native-failed' }
        }
        if ($case -eq 'RunTests') {
            $row.desktopObservations = $clr.lines[0]
            $row.windObservations = $wind.lines -join "`n"
            if ($ProbePlayer) { $row.nativeObservations = $native.lines -join "`n" }
        }
    }
    [pscustomobject] $row
}

$report = [ordered]@{
    dlrVersion = '1.3.5'
    revision = $revision
    sources = $sources
    guestSha256 = (Get-FileHash $guest).Hash
    dependencies = @($dependencies | ForEach-Object { [ordered]@{ name = [IO.Path]::GetFileName($_); sha256 = (Get-FileHash $_).Hash } })
    expressionLibrarySha256 = (Get-FileHash $expressionPath).Hash
    coreSha256 = if (Test-Path -LiteralPath (Join-Path (Split-Path $runnerPath) 'ManagedILInterpreter.dll')) {
        (Get-FileHash -LiteralPath (Join-Path (Split-Path $runnerPath) 'ManagedILInterpreter.dll')).Hash
    } elseif (Test-Path -LiteralPath (Join-Path (Split-Path $runnerPath) 'ManagedIL.dll')) {
        (Get-FileHash -LiteralPath (Join-Path (Split-Path $runnerPath) 'ManagedIL.dll')).Hash
    }
    backendSha256 = (Get-FileHash (Join-Path (Split-Path $runnerPath) 'WindEngine.Mod.DotNet.dll')).Hash
    player = $player
    totals = [ordered]@{
        selected = @($rows).Count
        passed = @($rows | Where-Object status -eq 'passed').Count
        windFailed = @($rows | Where-Object status -eq 'wind-failed').Count
        nativeFailed = @($rows | Where-Object nativeMatched -eq $false).Count
        desktopFailed = @($rows | Where-Object status -eq 'desktop-failed').Count
        desktopSkipped = @($rows | Where-Object status -eq 'desktop-skipped').Count
    }
    cases = @($rows)
}
$reportPath = Join-Path $output 'comparison.json'
$report | ConvertTo-Json -Depth 5 | Set-Content $reportPath
$rows | Format-Table case, status, clrExit, windExit, nativeExit
if ($rows | Where-Object { $_.status -like '*-failed' }) { throw "DLR interpreter test failures. See $reportPath." }
