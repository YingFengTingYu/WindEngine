#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string] $Runner,
    [string] $DlrSource = "$PSScriptRoot/../../../../artifacts/ironpython-probe/upstream/dlr",
    [string] $OutputDirectory = "$PSScriptRoot/../../../../artifacts/dlr-next/utils",
    [string] $ProbePlayer
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$DlrSource = (Resolve-Path -LiteralPath $DlrSource).Path
$Runner = (Resolve-Path -LiteralPath $Runner).Path
if ($ProbePlayer) { $ProbePlayer = (Resolve-Path -LiteralPath $ProbePlayer).Path }
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$generated = [IO.Directory]::CreateDirectory((Join-Path $output 'wrappers')).FullName
$project = Join-Path $PSScriptRoot 'DlrUtils.csproj'
$compare = Join-Path $PSScriptRoot '../../CoreClrOracle/compare-guest.ps1'

& (Join-Path $PSScriptRoot 'generate-wrappers.ps1') -DlrSource $DlrSource -OutputDirectory $generated

foreach ($suite in 'Dynamic', 'Scripting') {
    $counts = Get-Content -LiteralPath (Join-Path $generated "$($suite)Cases.json") -Raw | ConvertFrom-Json -AsHashtable
    $inputs = @('-c', 'Release', "-p:Suite=$suite", "-p:DlrSource=$DlrSource", '--nologo', '-v:minimal')
    $official = Join-Path $output "nunit-$suite"
    dotnet test $project @inputs -p:OfficialNUnit=true --artifacts-path $official --results-directory $official --logger 'trx;LogFileName=results.trx'
    [xml]$results = Get-Content -LiteralPath (Join-Path $official 'results.trx') -Raw
    $testCount = ($counts.Values | Measure-Object -Sum).Sum
    if ([int]$results.TestRun.ResultSummary.Counters.passed -ne $testCount) {
        throw "NUnit passed a different number of cases than the generated calls for Microsoft.$suite.Test."
    }
}

$comparisonErrors = [Collections.Generic.List[string]]::new()
foreach ($suite in 'Dynamic', 'Scripting') {
    $counts = Get-Content -LiteralPath (Join-Path $generated "$($suite)Cases.json") -Raw | ConvertFrom-Json -AsHashtable
    $guestOutput = Join-Path $output "guest-$suite"
    $inputs = @('-c', 'Release', "-p:Suite=$suite", "-p:DlrSource=$DlrSource", "-p:GeneratedCaseDirectory=$generated",
        '--artifacts-path', $guestOutput, '--nologo', '-v:minimal')
    dotnet build $project @inputs
    $bin = Join-Path $guestOutput 'bin/DlrUtils/release'
    $dependencies = @('Microsoft.Scripting.dll')
    if ($suite -eq 'Dynamic') { $dependencies += 'Microsoft.Dynamic.dll', 'Microsoft.Scripting.Metadata.dll' }
    $comparison = @{
        Guest = Join-Path $bin "Microsoft.$suite.Test.dll"
        GuestType = 'Cases'
        Runner = $Runner
        OutputDirectory = Join-Path $output "compare-$suite"
        Cases = @($counts.Keys)
        Dependencies = @($dependencies | ForEach-Object { Join-Path $bin $_ })
        WindProfile = 'language-runtime'
        ProbePlayer = $ProbePlayer
    }
    try {
        & $compare @comparison
    } catch {
        $comparisonErrors.Add($_.Exception.Message)
    }
}
if ($comparisonErrors.Count) { throw ($comparisonErrors -join [Environment]::NewLine) }
