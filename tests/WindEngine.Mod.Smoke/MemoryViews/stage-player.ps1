[CmdletBinding(DefaultParameterSetName = 'MemoryViews')]
param(
    [Parameter(Mandatory)][string]$Runner,
    [Parameter(Mandatory, ParameterSetName = 'MemoryViews')][string]$MemoryViewsSdk,
    [Parameter(Mandatory, ParameterSetName = 'MemoryViews')][string]$ArrayDataReferencesSdk,
    [Parameter(Mandatory, ParameterSetName = 'Additional')][hashtable[]]$Suites,
    [ValidateSet('x64', 'x86')][string]$DesktopArchitecture = 'x86',
    [Parameter(Mandatory)][string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$runnerPath = (Resolve-Path -LiteralPath $Runner).Path
if ($PSCmdlet.ParameterSetName -eq 'MemoryViews') {
    $Suites = @(foreach ($framework in 'net10.0', 'net11.0') {
        foreach ($name in 'MemoryViews', 'ArrayDataReferences') {
            $sdk, $type = if ($name -eq 'MemoryViews') { $MemoryViewsSdk, 'MemoryViews' }
                else { $ArrayDataReferencesSdk, 'ArrayDataCases' }
            $guest = (Resolve-Path -LiteralPath (Join-Path $sdk "bin/$name/release_$framework/$name.dll")).Path
            $selectors = @(& dotnet $runnerPath --selectors $guest $type)
            if ($LASTEXITCODE -or !$selectors.Count) { throw "Could not find selectors in $guest." }
            @{ Name = "$name-$framework"; Guest = $guest; Type = $type; Framework = $framework; Selectors = $selectors }
        }
    })
}

& (Join-Path $PSScriptRoot '../Web/RuntimeOperations/prepare.ps1') -Runner $runnerPath `
    -OutputDirectory $OutputDirectory -Suites $suites -DesktopArchitecture $DesktopArchitecture

$manifestPath = Join-Path $OutputDirectory 'manifest.json'
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json -AsHashtable
$rows = foreach ($case in $manifest.cases) {
    $profile = if ($case.selector.EndsWith('AfterCollection', [StringComparison]::Ordinal)) { 'gc' } else { 'default' }
    if ($profile -eq 'gc') { $case.profile = $profile }
    "$($case.suite)/$($case.selector)`t$($case.guest.file)`t$($case.adapter.file)`t$profile`t$($case.expected.file)"
}
$manifest | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath $manifestPath
$rows | Set-Content -LiteralPath (Join-Path $OutputDirectory 'cases.tsv')
