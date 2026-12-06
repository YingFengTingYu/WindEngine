param(
    [string]$OutputDirectory,
    [string]$BuildDirectory,
    [string]$Guest,
    [string[]]$Case,
    [string]$ModPackageVersion,
    [string]$NativePlayer,
    [ValidateSet('net10.0', 'net11.0')][string]$GuestTargetFramework = 'net10.0'
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../AssemblyTypes/PlayerReplay/common.ps1')
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/leanclr-validated' }
if ($NativePlayer) { $NativePlayer = (Resolve-Path -LiteralPath $NativePlayer).Path }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$logs = [IO.Directory]::CreateDirectory((Join-Path $out 'cases')).FullName
$dotnet = (Get-Command dotnet).Source
if (!$BuildDirectory) { $BuildDirectory = Join-Path $out 'sdk' }
$sdk = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($BuildDirectory)).FullName
$build = @('-c', 'Release', '-m:1', '--nologo', '-v:q', '--artifacts-path', $sdk)
if ($Guest) {
    $Guest = (Resolve-Path -LiteralPath $Guest).Path
} else {
    & $dotnet build (Join-Path $PSScriptRoot 'LeanClrValidated.csproj') @build -f $GuestTargetFramework
    if ($LASTEXITCODE) { throw 'Building the comparative guest failed.' }
    $Guest = Join-Path $sdk "bin/LeanClrValidated/release_$GuestTargetFramework/LeanClrValidated.dll"
}
if ($ModPackageVersion) { $build += "-p:ModPackageVersion=$ModPackageVersion" }
& $dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') @build
if ($LASTEXITCODE) { throw 'Building the Wind runner failed.' }

$runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
$entry = 'ValidatedCases'
$desktopRuntime = & $dotnet $guest --runtime
if ($LASTEXITCODE) { throw 'Could not identify the desktop CLR.' }
$selectors = @(& $dotnet $runner --selectors $guest $entry)
if ($LASTEXITCODE -or !$selectors.Count) { throw 'Could not discover cases in the compiled guest.' }

$catalog = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'upstream-catalog.json') -Raw | ConvertFrom-Json -AsHashtable
$exact = $catalog.validatedMembers
if (!$Case) { $Case = $selectors }
foreach ($name in $Case) {
    if ($selectors -cnotcontains $name) { throw "Unknown guest case $name." }
}

function Get-ReferencedMembers($Module, $EntryMethod) {
    $visited = [Collections.Generic.HashSet[Mono.Cecil.MethodDefinition]]::new()
    $pending = [Collections.Generic.Stack[Mono.Cecil.MethodDefinition]]::new()
    $pending.Push($EntryMethod)
    while ($pending.Count) {
        $method = $pending.Pop()
        if (!$visited.Add($method) -or !$method.HasBody) { continue }
        foreach ($instruction in $method.Body.Instructions) {
            $reference = $instruction.Operand
            if ($reference -isnot [Mono.Cecil.MethodReference]) { continue }
            $reference.FullName
            if ([object]::ReferenceEquals($reference.DeclaringType.Scope, $Module)) {
                $localMethod = $reference.Resolve()
                if ($localMethod) { $pending.Push($localMethod) }
            }
        }
    }
}

$cecil = Join-Path (Split-Path $runner) 'Mono.Cecil.dll'
$null = [Reflection.Assembly]::LoadFrom($cecil)
$assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($guest)
$references = @{}
try {
    $entryType = $assembly.MainModule.GetType($entry)
    foreach ($name in ($Case + @($exact.Keys) | Sort-Object -Unique)) {
        $method = $entryType.Methods | Where-Object { $_.Name -ceq $name -and $_.IsStatic -and
            $_.IsPublic -and !$_.HasParameters -and $_.ReturnType.FullName -ceq 'System.Void' }
        if (!$method) { throw "The compiled guest is missing $name." }
        $members = @(Get-ReferencedMembers $assembly.MainModule $method | Sort-Object -CaseSensitive -Unique)
        if ($exact.Contains($name) -and $members -cnotcontains $exact[$name]) {
            throw "The compiled guest case $name does not reference $($exact[$name])."
        }
        $references[$name] = @($members | Where-Object { $_ -ceq $exact[$name] -or
            $_ -cmatch ' System\.Array::(?:CreateInstance|GetLength|GetLowerBound|GetUpperBound|GetValue|SetValue|Clone|BinarySearch|Sort)(?:\(|<)' -or
            $_ -cmatch ' System\.Collections\.(?:Generic\.I?Comparer`1<.+>|IComparer)::(?:Create|Compare)\(' -or
            $_ -cmatch ' System\.String::(?:Join|Concat)(?:\(|<)' -or
            $_ -cmatch ' System\.Linq\.Enumerable::Concat<' -or
            $_ -cmatch ' System\.GC::Collect\(' -or
            $_ -ceq 'System.Guid System.Type::get_GUID()' -or
            $_ -ceq 'System.Int32 System.Collections.ICollection::get_Count()' -or
            $_ -cmatch ' System\.(?:ReadOnly)?Span`1<.+>::(?:Fill|ToArray|get_Item)\(' -or
            $_ -cmatch ' System\.Collections\.Generic\.(?:IList|ICollection|List|Dictionary|IDictionary|IReadOnlyDictionary)`\d<.+>::(?:\.ctor|get_Count|get_IsReadOnly|get_Item|set_Item|Add|Contains|ContainsValue|IndexOf)\(' -or
            $_ -cmatch ' System\.Collections\.ObjectModel\.ReadOnlyDictionary`2<.+>::\.ctor\(' })
    }
}
finally { $assembly.Dispose() }

function Test-Observations($Desktop, [string]$ExpectedOutput, $Replay, [string]$ReplayLog) {
    $replayOutput = [IO.File]::ReadAllText("$ReplayLog.stdout.log") -replace '\r\n', "`n"
    $Desktop.exit -eq 0 -and $Replay.exit -eq 0 -and $ExpectedOutput.Trim() -and
        $ExpectedOutput -ceq $replayOutput -and
        ($Desktop.errorText -replace '\r\n', "`n") -ceq ($Replay.errorText -replace '\r\n', "`n")
}

$results = @(foreach ($name in $Case) {
    $desktopLog = Join-Path $logs "$name.clr"
    $windLog = Join-Path $logs "$name.wind"
    $desktop = Invoke-ReplayProcess $dotnet @($guest, $name) $out $desktopLog
    $profile = if ($name -in 'GarbageCollect', 'GarbageCollectOverloads', 'GarbageWaitForPendingFinalizers') { 'gc' } else { 'default' }
    $wind = Invoke-ReplayProcess $dotnet @($runner, $guest, $entry, $name, $profile) $out $windLog
    $desktopOutput = [IO.File]::ReadAllText("$desktopLog.stdout.log") -replace '\r\n', "`n"
    $row = [ordered]@{
        case = $name
        validatedSignature = $exact[$name]
        memberReferences = $references[$name]
        profile = $profile
        desktopExit = $desktop.exit
        windExit = $wind.exit
        matched = Test-Observations $desktop $desktopOutput $wind $windLog
    }

    if ($NativePlayer) {
        $adapter = Join-Path $logs "$name.Adapter.dll"
        & $dotnet $runner --emit-adapter $guest $entry $name $adapter
        if ($LASTEXITCODE) { throw "Building the native callback adapter failed for $name." }
        $nativeLog = Join-Path $logs "$name.native"
        $nativeArgs = @('--probe', $guest, $adapter)
        if ($profile -eq 'gc') { $nativeArgs += 'gc' }
        $native = Invoke-ReplayProcess $NativePlayer $nativeArgs $out $nativeLog
        $row.nativeExit = $native.exit
        $row.nativeMatched = Test-Observations $desktop $desktopOutput $native $nativeLog
        $row.nativeObservations = @($native.lines).Count
        $row.adapterSha256 = Get-ReplayDigest $adapter
    }
    $row
})
$backend = Join-Path (Split-Path $runner) 'WindEngine.Mod.DotNet.dll'
$report = [ordered]@{
    upstreamRevision = $catalog.revision
    catalogSha256 = $catalog.catalogSha256
    guestTargetFramework = $GuestTargetFramework
    dotnetHost = $dotnet
    desktopRuntime = $desktopRuntime
    guest = $Guest
    guestSha256 = Get-ReplayDigest $guest
    backendSha256 = Get-ReplayDigest $backend
    backendVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($backend).ProductVersion
    modPackageVersion = $ModPackageVersion
    cases = @($results)
}
if ($NativePlayer) {
    $report.nativePlayer = [ordered]@{ path = $NativePlayer; sha256 = Get-ReplayDigest $NativePlayer }
}
$reportPath = Join-Path $out 'comparison.json'
$report | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $reportPath -Encoding utf8
$failed = @($results | Where-Object { !$_.matched -or ($NativePlayer -and !$_.nativeMatched) })
if ($failed.Count) { throw "Guest differs from desktop CLR for $($failed.case -join ', '). See $reportPath." }
Write-Output "$($results.Count) guest cases matched desktop CLR. See $reportPath."
