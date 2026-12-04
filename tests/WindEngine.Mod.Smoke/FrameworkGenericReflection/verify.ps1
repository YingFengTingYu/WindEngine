param([string]$OutputDirectory, [string]$Runner, [switch]$OracleOnly, [switch]$CompareLeanClr)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/framework-generic-reflection' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$version = (dotnet --version).Trim()
$sdkRow = dotnet --list-sdks | Where-Object { $_.StartsWith("$version [") } | Select-Object -First 1
if ($sdkRow -notmatch '\[(.+)\]$') { throw "Could not locate .NET SDK $version." }
$csc = Join-Path $Matches[1] "$version/Roslyn/bincore/csc.dll"
$referencePacks = Join-Path (Split-Path $Matches[1]) 'packs/Microsoft.NETCore.App.Ref'
$refPack = Get-ChildItem -LiteralPath $referencePacks -Directory -Filter '10.0.*' |
    Where-Object { $_.Name -match '^10\.0\.\d+$' } | Sort-Object { [version] $_.Name } -Descending | Select-Object -First 1
if (!$refPack) { throw 'Install the .NET 10 reference pack.' }
$ref = Join-Path $refPack.FullName 'ref/net10.0'
$source = Join-Path $PSScriptRoot 'Probe.cs'
$guest = Join-Path $out 'FrameworkGenericProbe.dll'
$selectors = 'ClosedTypes', 'OpenTypes', 'Constraints', 'Collections', 'Structs'
$report = [ordered]@{}

dotnet $csc /nologo /noconfig /nostdlib /optimize+ /deterministic+ /target:exe "/out:$guest" "/reference:$ref/System.Runtime.dll" `
    "/reference:$ref/System.Console.dll" "/reference:$ref/System.Collections.dll" $source
if ($LASTEXITCODE) { throw 'Framework generic fixture compilation failed.' }

function Save-Observation([string]$HostName, [string]$Method, [string]$Command, [string[]]$Options) {
    $log = Join-Path $out "$HostName-$Method.log"
    & $Command @Options *> $log
    $status = $LASTEXITCODE
    $lines = @(Get-Content -LiteralPath $log | Where-Object { $_ -and $_ -ne 'ok!' })
    $report[$HostName][$Method] = @{ exit = $status; output = $lines }
    if ($HostName -in 'net10', 'net11', 'wind' -and ($status -ne 0 -or !$lines.Count)) {
        throw "Incomplete result for $HostName/$Method. See $log."
    }
}

foreach ($major in '10','11') {
    $hostName = "net$major"
    $report[$hostName] = [ordered]@{}
    $runtime = dotnet --list-runtimes | Where-Object { $_ -match "^Microsoft.NETCore.App $major\.\d+\.\d+ \[" } |
        ForEach-Object { [version] ($_ -split ' ')[1] } | Sort-Object -Descending | Select-Object -First 1
    if (!$runtime) { throw "Install the .NET $major runtime." }
    $config = Join-Path $out "Probe.$hostName.runtimeconfig.json"
    @{ runtimeOptions = @{ rollForward = 'Disable'; framework = @{ name = 'Microsoft.NETCore.App'; version = $runtime.ToString() } } } |
        ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $config -Encoding utf8
    foreach ($method in $selectors) {
        Save-Observation $hostName $method 'dotnet' @('exec', '--runtimeconfig', $config, $guest, $method)
    }
}

if ($CompareLeanClr) {
    $monoRevision = '71e023be66f17e98f649c5316903b861a5f852bd'
    $coreRevision = '9a8ce810b75da72cc0c0e55c2c21480f9287c64c'
    $monoRoot = Join-Path $repo 'artifacts/leanclr-conformance'
    $coreRoot = Join-Path $repo 'artifacts/coreclr-contracts/archives'
    $monoBcl = Join-Path $monoRoot "source/leanclr-$monoRevision/src/libraries/mono-4.5"
    $coreBcl = Join-Path $coreRoot "leanclr-$coreRevision/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0"
    $monoRunner = Join-Path $monoRoot 'official-cli/build/bin/leanrun.exe'
    $coreRunner = Join-Path $coreRoot 'coreclr-runner/bin/leanrun.exe'
    $monoGuest = Join-Path $out 'FrameworkGenericMono.dll'
    dotnet $csc /nologo /noconfig /nostdlib /optimize+ /deterministic+ /define:LEGACY_MONO /target:exe "/out:$monoGuest" "/reference:$monoBcl/mscorlib.dll" $source
    if ($LASTEXITCODE) { throw 'Pinned LeanCLR Mono fixture compilation failed.' }
    $report['leanClrMono'] = [ordered]@{}
    $report['leanClrCoreClr'] = [ordered]@{}
    foreach ($method in $selectors) {
        Save-Observation 'leanClrMono' $method $monoRunner @('-l', $out, '-l', $monoBcl, '-e', "Probe::$method", 'FrameworkGenericMono')
        Save-Observation 'leanClrCoreClr' $method $coreRunner @('-l', $out, '-l', $coreBcl, '-e', "Probe::$method", 'FrameworkGenericProbe')
    }
}

if (!$OracleOnly) {
    if (!$Runner) {
        $sdk = Join-Path $out 'sdk'
        dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') --artifacts-path $sdk -c Release -m:1 --nologo -v:q
        if ($LASTEXITCODE) { throw 'Interpreter build failed.' }
        $Runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
    }
    $Runner = (Resolve-Path -LiteralPath $Runner).Path
    $report['wind'] = [ordered]@{}
    foreach ($method in $selectors) {
        Save-Observation 'wind' $method 'dotnet' @($Runner, $guest, 'Probe', $method, 'default')
    }
}

$report | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $out 'comparison.json') -Encoding utf8
foreach ($method in $selectors) {
    $expected = $report.net10[$method].output -join "`n"
    if (($report.net11[$method].output -join "`n") -cne $expected -or
        (!$OracleOnly -and ($report.wind[$method].output -join "`n") -cne $expected)) {
        throw "Desktop runtime or interpreter observation differs for $method. See $out."
    }
}
Write-Output "Matched $($selectors.Count) FrameworkGenericReflection cases. See $out."
