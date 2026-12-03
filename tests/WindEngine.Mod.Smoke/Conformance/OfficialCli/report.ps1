param(
    [Parameter(Mandatory)][string]$Directory,
    [switch]$PublishedPackage
)
$ErrorActionPreference = 'Stop'
$info = Get-Content -Raw -LiteralPath (Join-Path $Directory 'summary.json') | ConvertFrom-Json
$cases = @(Get-Content -LiteralPath (Join-Path $Directory 'cases.jsonl') | ConvertFrom-Json)
$columns = @('suite','source','method','original','desktop','official','windDefault','windGranted','windGrantedMono')
$snapshot = [ordered]@{
    revision = $info.revision
    host = $info.host
    os = $info.os
    desktopRuntime = $info.runtime
    official = [ordered]@{ host = $info.officialHost; bcl = $info.officialBcl; threading = $info.officialThreading; console = 'redirected without terminal' }
    package = if ($PublishedPackage) { '0.0.0-local.gd55342d9830b4eab8996396d86e42b8a' } else { 'source' }
    sha256 = [ordered]@{ leanrun = $info.leanrunSha256; monoMscorlib = $info.monoMscorlibSha256; windVm = $info.windVmSha256; upstreamInputDlls = $info.inputDllSha256 }
    columns = $columns
    controls = @($info.controls | ForEach-Object { ,@($_.Suite,$_.Source,$_.Name,$_.OriginalStatus,$_.Desktop.Status,$_.Official.Status,$_.DefaultVm.Status,$_.GrantedVm.Status,$_.GrantedMono.Status) })
    cases = @($cases | ForEach-Object { ,@($_.Suite,$_.Source,$_.Name,$_.OriginalStatus,$_.Desktop.Status,$_.Official.Status,$_.DefaultVm.Status,$_.GrantedVm.Status,$_.GrantedMono.Status) })
}
$portable = Join-Path $Directory 'portable-snapshot.json'
$snapshot | ConvertTo-Json -Depth 8 | Set-Content -Encoding utf8 -LiteralPath $portable
if ($PublishedPackage) { return }

$baseline = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'published-baseline.json') | ConvertFrom-Json
if ($baseline.revision -ne $info.revision -or $baseline.host -ne $info.host -or ($baseline.columns -join '/') -ne ($columns -join '/')) {
    throw 'Incompatible published reference schema, source or platform.'
}
$published = @{}
foreach ($old in $baseline.cases) { $published.Add("$($old[0])|$($old[1])|$($old[2])", $old) }
$paired = foreach ($row in $cases) {
    $key = "$($row.Suite)|$($row.Source)|$($row.Name)"
    $old = $published[$key]
    if (!$old) { throw "Missing published row $key." }
    $matchesOfficial = if ($row.GrantedMono.Status -eq $row.Official.Status) { 'same outcome' } else { 'different outcome' }
    [pscustomobject][ordered]@{
        Suite = $row.Suite
        Source = $row.Source
        Method = $row.Name
        OriginalStatus = $old[3]
        PublishedDesktop = $old[4]
        DesktopNow = $row.Desktop.Status
        PublishedOfficial = $old[5]
        OfficialNow = $row.Official.Status
        PublishedDefault = $old[6]
        CurrentDefault = $row.DefaultVm.Status
        PublishedGranted = $old[7]
        CurrentGranted = $row.GrantedVm.Status
        CurrentGrantedMono = $row.GrantedMono.Status
        MonoVersusOfficial = $matchesOfficial
    }
}
if ($paired.Count -ne $published.Count) { throw 'The current report does not include every published case.' }
$paired | Export-Csv -Delimiter "`t" -NoTypeInformation -Encoding utf8 -LiteralPath (Join-Path $Directory 'published-vs-current.tsv')
