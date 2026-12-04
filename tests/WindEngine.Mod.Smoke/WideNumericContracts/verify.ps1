#Requires -Version 7.4
param(
    [string]$OutputDirectory,
    [string]$Runner,
    [string]$X86Dotnet = (Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'dotnet/dotnet.exe'),
    [string[]]$Cases,
    [switch]$CompareLeanClr,
    [switch]$AllowDifferences,
    [switch]$StagePlayer
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$tests = Split-Path -Parent $PSScriptRoot
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/wide-numeric-contracts/source' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$flags = @('--artifacts-path', "$out/sdk", '-c', 'Release', '-m:1', '--nologo', '-v:q')
$selectors = @(
    'HalfDirect', 'HalfBits', 'HalfGeneric', 'HalfText',
    'Int128Direct', 'UInt128Direct', 'WideChecked', 'WideGeneric', 'WideConversions', 'WideGenericConversions',
    'WideConversionPointers', 'WideText', 'WideEndian', 'WideGenericEndian', 'WideReverseOverlap', 'WideBitConverter',
    'WideBoxing', 'WideReflection', 'WideInterfaceMap', 'WideArrays', 'WideHalfSpan', 'WideSpan', 'WideStructLayout',
    'WideTupleLayout', 'WideNativeLayout', 'NativeIntegerBits', 'BinarySpanEdges'
)
if ($Cases) {
    $unknown = @($Cases | Where-Object { $_ -cnotin $selectors })
    if ($unknown.Count) { throw "Unrecognized wide numeric selectors: $($unknown -join ', ')." }
    $selectors = @($selectors | Where-Object { $_ -cin $Cases })
}

dotnet build "$PSScriptRoot/WideNumericContracts.csproj" @flags
if ($LASTEXITCODE) { throw 'Building the wide numeric guest failed.' }
if (!$Runner) {
    dotnet build "$tests/CoreClrOracle/WindRunner.csproj" @flags
    if ($LASTEXITCODE) { throw 'Building the interpreter failed.' }
    $Runner = "$out/sdk/bin/WindRunner/release/WindRunner.dll"
}
$Runner = (Resolve-Path -LiteralPath $Runner).Path
$hosts = [ordered]@{ x64 = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source }
if ($X86Dotnet) { $hosts.x86 = (Resolve-Path -LiteralPath $X86Dotnet).Path }
if ($StagePlayer -and !$hosts.x86) { throw 'Staging both Windows architectures and the browser requires an x86 desktop host.' }
$hostInfo = [ordered]@{}
foreach ($architecture in $hosts.Keys) {
    $info = @(& $hosts[$architecture] --info)
    if ($LASTEXITCODE -or ($info -join "`n") -notmatch "Architecture:\s+$architecture") {
        throw "Expected an $architecture .NET host for the comparison."
    }
    $info | Set-Content -LiteralPath "$out/$architecture.desktop-info.txt"
    $hostInfo[$architecture] = $hosts[$architecture]
}

$reports = [ordered]@{}
$failures = [Collections.Generic.List[string]]::new()
$leanDifferences = [Collections.Generic.List[string]]::new()
$frameworks = 'net10.0', 'net11.0'
$suites = foreach ($framework in $frameworks) {
    $guest = "$out/sdk/bin/WideNumericContracts/release_$framework/WideNumericContracts.dll"
    $reports[$framework] = [ordered]@{}
    foreach ($architecture in $hosts.Keys) {
        $directory = "$out/$framework/$architecture"
        $lean = $CompareLeanClr -and $framework -eq 'net10.0' -and $architecture -eq 'x64'
        try {
            & "$tests/CoreClrOracle/compare-guest.ps1" -Guest $guest -GuestType WideNumericProbe -Runner $Runner `
                -Cases $selectors -OutputDirectory $directory -ClrHost $hosts[$architecture] -CompareLeanClr:$lean | Out-Host
        } catch {
            if ($_.Exception.Message -notlike 'Fixture observations differ.*') { throw }
        }
        $report = Get-Content -LiteralPath "$directory/comparison.json" -Raw | ConvertFrom-Json
        $reports[$framework][$architecture] = $report
        foreach ($case in $report.cases) {
            if (!$case.windMatched) { $failures.Add("$framework/$architecture/$($case.case)") }
            if ($lean -and !$case.leanMatched) { $leanDifferences.Add($case.case) }
        }
    }
    @{ Name = "WideNumericContracts-$framework"; Guest = $guest; Type = 'WideNumericProbe'; Framework = $framework; Selectors = $selectors }
}

function Same-DesktopOutput([string]$First, [string]$Second, [string]$Selector) {
    (Get-FileHash -LiteralPath "$out/$First/$Selector.clr.stdout.log").Hash -eq
        (Get-FileHash -LiteralPath "$out/$Second/$Selector.clr.stdout.log").Hash
}

$frameworkDifferences = [ordered]@{}
foreach ($architecture in $hosts.Keys) {
    $frameworkDifferences[$architecture] = @($selectors | Where-Object {
        !(Same-DesktopOutput "net10.0/$architecture" "net11.0/$architecture" $_)
    })
}
$portable = [ordered]@{}
$widthSpecific = [ordered]@{}
if ($hosts.x86) {
    foreach ($framework in $frameworks) {
        $widthSpecific[$framework] = @($selectors | Where-Object {
            !(Same-DesktopOutput "$framework/x64" "$framework/x86" $_)
        })
        $portable[$framework] = @($selectors | Where-Object { $_ -cnotin $widthSpecific[$framework] })
    }
}

$summary = [ordered]@{
    runner = $Runner
    runnerSha256 = (Get-FileHash -LiteralPath $Runner).Hash
    hosts = $hostInfo
    matrices = $reports
    windDifferences = @($failures)
    leanDifferences = @($leanDifferences)
    frameworkDifferences = $frameworkDifferences
    portable = $portable
    widthSpecific = $widthSpecific
}
$summary | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath "$out/comparison.json"
if ($failures.Count -and !$AllowDifferences) {
    throw "Wide numeric observations differ for $($failures -join ', '). See $out/comparison.json."
}
if ($StagePlayer) {
    foreach ($architecture in $hosts.Keys) {
        & "$tests/MemoryViews/stage-player.ps1" -Runner $Runner -Suites $suites -DesktopArchitecture $architecture `
            -OutputDirectory "$out/player/$architecture"
    }
    $sharedCases = foreach ($framework in $frameworks) {
        foreach ($selector in $portable[$framework]) { "WideNumericContracts-$framework/$selector" }
    }
    $browserRows = @(Get-Content -LiteralPath "$out/player/x86/cases.tsv" | Where-Object {
        ($_ -split "`t", 2)[0] -cin $sharedCases
    })
    [IO.File]::WriteAllLines("$out/player/x86/cases.portable.tsv", [string[]]$browserRows)
}
Write-Output "Recorded wide numeric comparisons in $out/comparison.json."
