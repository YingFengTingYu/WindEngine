param(
    [Parameter(Mandatory)][string]$WprData,
    [string]$Xap = "$PSScriptRoot/../../artifacts/wp7/WP7Smoke.xap"
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$id = '940EA66E-E503-4B97-BE53-2E8DD082991E'
$package = "$WprData/AppData/$id"
$metadata = Get-Content -LiteralPath "$package/wpr-package.json" -Raw | ConvertFrom-Json
$hash = (Get-FileHash -LiteralPath $Xap).Hash
if ($metadata.Sha256 -ne $hash) { throw "WPR imported a different XAP: $($metadata.Sha256)" }
$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Xap).Path)
try {
    $assemblies = @($zip.Entries | Where-Object FullName -like '*.dll')
    $expectedParts = ([xml](Get-Content -LiteralPath "$PSScriptRoot/AppManifest.xml" -Raw)).Deployment.'Deployment.Parts'.AssemblyPart
    if (Compare-Object $assemblies.FullName $expectedParts.Source -CaseSensitive) { throw 'Unexpected assembly set' }
    $manifest = $zip.GetEntry('AppManifest.xaml')
    if (!$manifest) { throw 'WPR would have to synthesize the application entry point' }
    $reader = [IO.StreamReader]::new($manifest.Open())
    try { $deployment = ([xml]$reader.ReadToEnd()).Deployment }
    finally { $reader.Dispose() }
    if ($deployment.EntryPointAssembly -cne 'WP7Smoke' -or $deployment.EntryPointType -cne 'WP7Smoke.BeaconGame' -or
        (Compare-Object $assemblies.Name $deployment.'Deployment.Parts'.AssemblyPart.Source -CaseSensitive)) {
        throw 'XAP manifest and application assemblies disagree'
    }
    foreach ($assembly in $assemblies) {
        $inputStream = $assembly.Open()
        try { $expected = (Get-FileHash -InputStream $inputStream).Hash }
        finally { $inputStream.Dispose() }
        $name = $assembly.Name
        if ((Get-FileHash -LiteralPath "$package/$name.original").Hash -ne $expected) {
            throw "WPR source mismatch for $name"
        }
    }
} finally { $zip.Dispose() }

$report = Get-Item -LiteralPath "$WprData/IsolatedStore/$id/AppFiles/Beacon.txt"
if ($report.LastWriteTimeUtc -lt ([DateTimeOffset]$metadata.InstalledAt).UtcDateTime) {
    throw 'Beacon report predates this installation'
}
$rows = @(Get-Content -LiteralPath $report.FullName)
if ($rows.Count -ne 6 -or $rows[0] -ne 'stream=ok' -or
    $rows -notcontains 'worker=ok' -or $rows -notcontains 'graphics=ok') {
    throw 'Missing packaged stream, worker or graphics checks'
}
$rows = @($rows | Where-Object { $_ -notmatch '^(stream|worker|graphics)=ok$' })
$lastFrame = 0
foreach ($i in 0,1) {
    if ($rows[$i] -notmatch '^frame=(\d+) update=(\d+)(( [0-9A-F]{8}){7})$' -or
        [int]$Matches[1] -le $lastFrame -or [int]$Matches[2] -lt @(5,60)[$i]) {
        throw "Unexpected frame record: $($rows[$i])"
    }
    $lastFrame = [int]$Matches[1]
    $pixels = $Matches[3].Trim().Split(' ')
    $expected = 'FF302010','FF2040E0','FF40D020','FFD08040','FF20C0F0','FF804078','FFF5E67C'
    foreach ($j in 0..6) {
        foreach ($offset in 0,2,4,6) {
            $actual = [Convert]::ToInt32($pixels[$j].Substring($offset,2),16)
            $reference = [Convert]::ToInt32($expected[$j].Substring($offset,2),16)
            $tolerance = if ($offset -eq 0) { 0 } else { 1 }
            if ([Math]::Abs($actual - $reference) -gt $tolerance) { throw "Bad sample $j at frame $lastFrame" }
        }
    }
}
if ($rows[2] -notmatch '^updates=(\d+) draws=(\d+) touches=(\d+) left=(\d+) right=(\d+) back=True$' -or
    [int]$Matches[1] -lt 60 -or [int]$Matches[2] -lt $lastFrame -or [int]$Matches[3] -lt 2 -or
    [int]$Matches[4] -ge 80 -or [int]$Matches[5] -le 240) {
    throw "Expected motion across the screen followed by Back: $($rows[2])"
}
$rows
"PASS WPR source XAP $hash, $($assemblies.Count) assemblies, independent asset streams, 14 pixels, touch and Back"
