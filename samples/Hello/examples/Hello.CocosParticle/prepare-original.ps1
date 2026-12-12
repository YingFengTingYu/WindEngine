param(
    [Parameter(Mandatory = $true)][string]$Apk,
    [string]$OutputDirectory,
    [string]$Configuration = 'Release'
)
$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../..'))
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repoRoot 'artifacts/cocos-particle' }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$assetRoot = Join-Path $OutputDirectory 'assets'
New-Item -ItemType Directory -Force $assetRoot | Out-Null
$effects = [ordered]@{
    Rain = 'assets/res/arts/particle/rain.plist'
    Snow = 'assets/res/arts/particle/zmsnow.plist'
    SmallSnow = 'assets/res/arts/particle/smallsnow.plist'
    Firework = 'assets/res/arts/particle/firework.plist'
    NewYearFirework = 'assets/res/activityui/newyear/firework.plist'
    DrawPoint = 'assets/res/pet/pettrainer/petlection/drawpoint.plist'
    LegacyRain = 'assets/res/rain.plist'
    LegacyParticle = 'assets/res/1.plist'
}
$resources = @()
$provenance = @()
$archive = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Apk))
try {
    foreach ($effect in $effects.GetEnumerator()) {
        $entry = $archive.GetEntry($effect.Value)
        if (!$entry) { throw "Missing APK entry: $($effect.Value)" }
        $plistPath = Join-Path $assetRoot "$($effect.Key).plist"
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $plistPath, $true)
        # Ignore the external Apple DTD; Android plists may put fractional values in integer elements.
        $settings = [Xml.XmlReaderSettings]::new()
        $settings.DtdProcessing = [Xml.DtdProcessing]::Ignore
        $settings.XmlResolver = $null
        $reader = [Xml.XmlReader]::Create($plistPath, $settings)
        try { $document = [Xml.XmlDocument]::new(); $document.XmlResolver = $null; $document.Load($reader) } finally { $reader.Dispose() }
        $textureName = $document.SelectSingleNode('/plist/dict/key[text()="textureFileName"]/following-sibling::*[1]').InnerText
        $textureEntryName = $effect.Value.Substring(0, $effect.Value.LastIndexOf('/') + 1) + [IO.Path]::GetFileName($textureName)
        $textureEntry = $archive.GetEntry($textureEntryName)
        $texturePath = Join-Path $assetRoot "$($effect.Key).png"
        if ($textureEntry) {
            [IO.Compression.ZipFileExtensions]::ExtractToFile($textureEntry, $texturePath, $true)
        } else {
            $embedded = $document.SelectSingleNode('/plist/dict/key[text()="textureImageData"]/following-sibling::*[1]')
            if (!$embedded) { throw "Missing APK texture: $textureEntryName" }
            $compressed = [Convert]::FromBase64String($embedded.InnerText)
            $compressedStream = [IO.MemoryStream]::new($compressed, $false)
            if ($compressed[0] -eq 31 -and $compressed[1] -eq 139) {
                $inflater = [IO.Compression.GZipStream]::new($compressedStream, [IO.Compression.CompressionMode]::Decompress)
            } else {
                $inflater = [IO.Compression.ZLibStream]::new($compressedStream, [IO.Compression.CompressionMode]::Decompress)
            }
            $textureFile = [IO.File]::Create($texturePath)
            try { $inflater.CopyTo($textureFile) } finally { $textureFile.Dispose(); $inflater.Dispose(); $compressedStream.Dispose() }
            $textureEntryName = "$($effect.Value)#textureImageData"
        }
        $textureId = "$($effect.Key)Texture"
        $resources += [ordered]@{ id = $textureId; group = $effect.Key; type = 'wind.image'; source = "assets/$($effect.Key).png" }
        $resources += [ordered]@{ id = $effect.Key; group = $effect.Key; type = 'wind.cocos-particle'; source = "assets/$($effect.Key).plist"; properties = @{ texture = $textureId } }
        $provenance += [ordered]@{
            effect = $effect.Key; plist = $effect.Value; plistSha256 = (Get-FileHash $plistPath -Algorithm SHA256).Hash.ToLowerInvariant()
            texture = $textureEntryName; textureSha256 = (Get-FileHash $texturePath -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    }
} finally { $archive.Dispose() }
$manifest = [ordered]@{ package = 'cocos-original'; namespace = 'WindEngine.Samples'; class = 'OriginalParticles'; resources = $resources }
$manifestPath = Join-Path $OutputDirectory 'original.pack.json'
[IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 10) + "`n", [Text.UTF8Encoding]::new($false))
[IO.File]::WriteAllText((Join-Path $OutputDirectory 'source-files.json'), ($provenance | ConvertTo-Json -Depth 10) + "`n", [Text.UTF8Encoding]::new($false))
dotnet build (Join-Path $repoRoot 'tools/WindEngine.Particles.Cocos.Build') -c $Configuration -p:NuGetAudit=false --disable-build-servers -v:q
if ($LASTEXITCODE) { throw 'Particle compiler build failed.' }
$plugin = Join-Path $repoRoot "tools/WindEngine.Particles.Cocos.Build/bin/$Configuration/net10.0/WindEngine.Particles.Cocos.Build.dll"
dotnet run --project (Join-Path $repoRoot 'tools/WindEngine.Pack') -c $Configuration -p:NuGetAudit=false -- bundle $manifestPath (Join-Path $OutputDirectory 'original.catalog') --plugin $plugin
if ($LASTEXITCODE) { throw 'Original particle packing failed.' }
Write-Output "Prepared original resources: $(Join-Path $OutputDirectory 'original.catalog')"
