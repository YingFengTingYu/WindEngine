param(
    [string]$OutputDirectory,
    [string]$Runner,
    [string]$ClrHost = 'dotnet',
    [string]$NativePlayer,
    [string]$LeanCli,
    [string]$LeanBclDirectory
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
if ([bool]$LeanCli -ne [bool]$LeanBclDirectory) { throw 'Supply both the pinned LeanCLR CLI and its BCL directory.' }
if ($LeanCli) {
    $LeanCli = (Resolve-Path -LiteralPath $LeanCli).Path
    $LeanBclDirectory = (Resolve-Path -LiteralPath $LeanBclDirectory).Path
}
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/framework-token-references' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdk = Join-Path $out 'sdk'
$flags = @('--artifacts-path', $sdk, '-c', 'Release', '-m:1', '--nologo', '-v:q')
dotnet build (Join-Path $PSScriptRoot 'FrameworkTokenReferences.csproj') @flags
if ($LASTEXITCODE) { throw 'Could not build the reference token fixture.' }
if (!$Runner) {
    dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') @flags
    if ($LASTEXITCODE) { throw 'Could not build the Wind runner.' }
    $Runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
}
$Runner = (Resolve-Path -LiteralPath $Runner).Path
$guest = Join-Path $sdk 'bin/FrameworkTokenReferences/release/FrameworkTokenReferences.dll'
$type = 'FrameworkTokenCases'
if ($NativePlayer) {
    $NativePlayer = (Resolve-Path -LiteralPath $NativePlayer).Path
    $pe = [System.Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($NativePlayer))
    try {
        if ($pe.PEHeaders.CorHeader -or $pe.PEHeaders.CoffHeader.Machine -notin 'Amd64','I386') {
            throw 'Expected a published Windows x64 or x86 NativeAOT player.'
        }
        $nativeMachine = $pe.PEHeaders.CoffHeader.Machine.ToString()
    } finally { $pe.Dispose() }
    $staging = [IO.Directory]::CreateDirectory((Join-Path $out 'native-input')).FullName
    Copy-Item -LiteralPath $guest -Destination (Join-Path $staging 'FrameworkMap.dll')
}
$cases = @('TypeReferences', 'TypeSpecifications', 'MethodReference', 'FieldReference', 'GenericFieldReference',
    'MethodSpecifications', 'ArrayMemberReferences', 'ArrayMemberReferenceInventory', 'SignatureBlobs', 'UserStrings',
    'FileReference')

function Read-Observation($program, $arguments, $logs) {
    $lines = @(& $program @arguments 2>"$logs.stderr.log")
    $status = $LASTEXITCODE
    [IO.File]::WriteAllLines("$logs.stdout.log", [string[]]$lines)
    @{ lines = $lines; code = $status }
}

$results = foreach ($case in $cases) {
    $logs = Join-Path $out $case
    $clr = Read-Observation $ClrHost @($guest, $case) "$logs.clr"
    $wind = Read-Observation dotnet @($Runner, $guest, $type, $case, 'default') "$logs.wind"
    $row = [ordered]@{
        case = $case
        clrExit = $clr.code
        windExit = $wind.code
        observations = $clr.lines.Count
        matched = $clr.code -eq 0 -and $wind.code -eq 0 -and $clr.lines.Count -gt 0 -and
            ($clr.lines -join "`n") -ceq ($wind.lines -join "`n")
    }
    if ($LeanCli) {
        $lean = Read-Observation $LeanCli @('-l', (Split-Path $guest), '-l', $LeanBclDirectory,
            '-e', "${type}::$case", 'FrameworkTokenReferences') "$logs.lean"
        $expected = @($clr.lines)
        if ($case -eq 'TypeSpecifications' -and $expected.Count -ge 2) {
            $expected[-2] = 'unexpected success'
            $expected[-1] = 'unexpected success'
        }
        if ($case -eq 'ArrayMemberReferences' -and $expected.Count -ge 12) {
            $expected[3] = '0/0/0'
            $row.leanArrayConstructor = $lean.lines[11]
            if ($row.leanArrayConstructor -cin 'ok/0','TargetInvocationException/OverflowException') {
                $expected[11] = $row.leanArrayConstructor
            }
        }
        if ($case -eq 'UserStrings' -and $expected.Count -ge 11) {
            $expected[8] = 'ArgumentOutOfRangeException/metadataToken'
            $expected[10] = '0/00000000'
        }
        $row.leanExit = $lean.code
        $row.leanMatched = $lean.code -eq 0 -and $lean.lines[-1] -ceq 'ok!' -and
            ($expected -join "`n") -ceq (($lean.lines | Select-Object -SkipLast 1) -join "`n")
    }
    if ($NativePlayer) {
        dotnet $Runner --emit-adapter $guest $type $case (Join-Path $staging 'Adapter.dll')
        if ($LASTEXITCODE) { throw "Adapter generation failed for $case." }
        [IO.File]::WriteAllLines((Join-Path $staging 'expected.txt'), [string[]]$clr.lines)
        $native = Read-Observation $NativePlayer @('--framework-map', $staging) "$logs.native"
        $row.nativeExit = $native.code
        $row.nativeMatched = $native.code -eq 0 -and $native.lines.Count -eq $clr.lines.Count + 1 -and
            $native.lines[-1] -ceq "PASS framework interface maps matched $($clr.lines.Count) lines from the desktop CLR." -and
            (($native.lines | Select-Object -SkipLast 1) -join "`n") -ceq ($clr.lines -join "`n")
    }
    [pscustomobject]$row
}

$policyLogs = Join-Path $out 'BlockedFileCall.wind'
$policy = Read-Observation dotnet @($Runner, $guest, $type, 'BlockedFileCall', 'default') $policyLogs
$blocked = $policy.code -ne 0 -and ($policy.lines -join "`n") -ceq 'resolved=Exists' -and
    (Select-String -LiteralPath "$policyLogs.stderr.log" -SimpleMatch "Unsupported mod call 'System.Boolean System.IO.File::Exists(System.String)'")

$summary = [ordered]@{
    clrHost = (Get-Command $ClrHost).Source
    guestSha256 = (Get-FileHash -LiteralPath $guest).Hash
    backendSha256 = (Get-FileHash -LiteralPath (Join-Path (Split-Path $Runner) 'WindEngine.Mod.DotNet.dll')).Hash
    cases = $results
    fileCallBlocked = [bool]$blocked
}
if ($LeanCli) {
    $summary.leanCliSha256 = (Get-FileHash -LiteralPath $LeanCli).Hash
    $summary.leanCoreLibSha256 = (Get-FileHash -LiteralPath (Join-Path $LeanBclDirectory 'System.Private.CoreLib.dll')).Hash
}
if ($NativePlayer) {
    $summary.nativeMachine = $nativeMachine
    $summary.nativePlayerSha256 = (Get-FileHash -LiteralPath $NativePlayer).Hash
}
$summary | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $out 'comparison.json')

$failed = @($results | Where-Object { !$_.matched -or ($LeanCli -and !$_.leanMatched) -or ($NativePlayer -and !$_.nativeMatched) } | ForEach-Object { $_.case })
if ($failed.Count) { throw "Framework token observations differed in $($failed -join ', '). See $out." }
if (!$blocked) { throw 'Resolving the file API reference did not preserve the execution guard.' }
$observations = ($results | ForEach-Object { $_.observations } | Measure-Object -Sum).Sum
Write-Output "Wind and desktop CLR matched all $observations observations across $($results.Count) framework token cases."
if ($LeanCli) { Write-Output 'LeanCLR matched the recorded behavior for generic contexts, array methods and user-string boundaries.' }
Write-Output 'Wind resolved File.Exists and rejected its invocation with the filesystem profile disabled.'
exit 0
