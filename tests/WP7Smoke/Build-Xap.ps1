param(
    [string]$PhoneRefs = $env:WP71ReferenceAssemblies,
    [string]$Assets,
    [string]$IconSource,
    [string]$IconBackground,
    [string]$IconForeground
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (!$PhoneRefs) { throw "Supply -PhoneRefs or set WP71ReferenceAssemblies." }
$PhoneRefs = (Resolve-Path $PhoneRefs).Path
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$dest = "$root/artifacts/wp7"
$stage = (New-Item -ItemType Directory -Path "$dest/package-$([guid]::NewGuid().ToString('N'))").FullName
$properties = @("-p:PhoneRefs=$PhoneRefs", "-p:WindEngineWP7PhoneServices=true", "-p:WindEnginePhoneStage=$stage")
if ($Assets) { $properties += "-p:WindEnginePhoneAssets=$((Resolve-Path -LiteralPath $Assets).Path)" }
dotnet build "$PSScriptRoot/WP7Smoke.csproj" -c Release @properties '-t:Build;WindEngineStagePhoneContent'
if ($LASTEXITCODE) { throw 'WP7.1 build failed' }
# AppManifest.xml is the SDK template name. The XAP loader reads AppManifest.xaml.
Copy-Item "$PSScriptRoot/AppManifest.xml" "$stage/AppManifest.xaml"
Copy-Item "$PSScriptRoot/WMAppManifest.xml" -Destination $stage
Copy-Item "$root/licenses/components/Markdig/license.txt" "$stage/LICENSE.Markdig.txt"
Copy-Item "$root/licenses/components/NLayer/LICENSE.NLayer.txt" $stage
foreach ($bundle in Get-ChildItem -LiteralPath "$stage/wind-assets" -Filter '*.bundle') {
    if ((Get-FileHash -LiteralPath $bundle.FullName).Hash -ne $bundle.BaseName) { throw "Invalid bundle $bundle" }
}
Copy-Item -LiteralPath "$root/licenses/components/Noto" -Destination "$stage/Noto" -Recurse
Copy-Item -LiteralPath "$root/licenses/components/Unifont" -Destination "$stage/Unifont" -Recurse
[IO.File]::WriteAllBytes("$stage/wind-assets/stream.bin", [byte[]](3, 17, 29, 41))
$manifest = [xml](Get-Content "$stage/AppManifest.xaml" -Raw)
$names = foreach ($item in $manifest.Deployment.'Deployment.Parts'.AssemblyPart) {
    $file = $item.Source
    Copy-Item "$PSScriptRoot/bin/Release/wp71/$file" $stage
    [IO.Path]::GetFileNameWithoutExtension($file)
}
$package = dotnet msbuild "$PSScriptRoot/WP7Smoke.csproj" "-p:PhoneRefs=$PhoneRefs" -getProperty:PkgILBackport_Build
if ($LASTEXITCODE -or !$package) { throw 'ILBackport.Build restore failed' }
Copy-Item "$package/LICENSE","$package/tools/wp7/LICENSE.SharpZipLib.txt","$package/tools/wp7/THIRD-PARTY.wp7.txt" $stage
& "$root/src/platforms/WindEngine.Platforms.WP7/Test-PhoneAssemblies.ps1" -Package $package -Directory $stage -PhoneRefs $PhoneRefs -Names $names

$makeIcons = "$root/src/platforms/WindEngine.Platforms.WP7/New-PhoneIcons.ps1"
if ($IconSource -and ($IconBackground -or $IconForeground)) { throw 'Supply a single icon or two layers.' }
if ($IconSource) {
    & $makeIcons -Destination $stage -Source $IconSource
} elseif ($IconBackground -or $IconForeground) {
    if (!$IconBackground -or !$IconForeground) { throw 'Both icon layers are required.' }
    & $makeIcons -Destination $stage -Background $IconBackground -Foreground $IconForeground
} else {
    # Provide a generated master for the smoke test when no game artwork is supplied.
    Add-Type -AssemblyName System.Drawing
    $size = 1024
    $bitmap = [System.Drawing.Bitmap]::new($size, $size)
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $g.Clear([System.Drawing.Color]::FromArgb(16,32,48))
        foreach ($i in 0..4) {
            $h = @(24,44,66,32,52)[$i] * $size / 100
            $g.FillRectangle([System.Drawing.Brushes]::Turquoise, [float](($i * 15 + 15) * $size / 100),
                [float](($size-$h)/2), [float]($size/10), [float]$h)
        }
        $bitmap.Save("$stage.master.png", [System.Drawing.Imaging.ImageFormat]::Png)
    } finally { $g.Dispose(); $bitmap.Dispose() }
    try { & $makeIcons -Destination $stage -Source "$stage.master.png" }
    finally { Remove-Item -LiteralPath "$stage.master.png" }
}
# The smoke package is fully offline. Read its catalogs with the same Core used by WindPack.
$null = [Reflection.Assembly]::LoadFrom("$root/tools/WindEngine.Pack/bin/Release/net10.0/WindEngine.dll")
foreach ($catalog in Get-ChildItem -LiteralPath "$stage/wind-assets" -Filter '*.catalog') {
    $source = $catalog.OpenRead()
    try { $data = [WindEngine.Assets.Catalog.AssetMetadata]::ReadCatalog($source) }
    finally { $source.Dispose() }
    foreach ($item in $data.Bundles) {
        $file = [IO.FileInfo]::new("$stage/wind-assets/$($item.Hash).bundle")
        if (!$file.Exists -or $file.Length -ne $item.Length) { throw "Missing or truncated bundle $file for $catalog" }
    }
}
# Keep incremental builds comparable even when the icons and stream are generated again.
$archive = [IO.Compression.ZipFile]::Open("$stage.xap", [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in Get-ChildItem -LiteralPath $stage -Recurse -File | Sort-Object FullName) {
        $relative = [IO.Path]::GetRelativePath($stage, $file.FullName).Replace('\', '/')
        $entry = $archive.CreateEntry($relative)
        $entry.LastWriteTime = [DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
        $source = $file.OpenRead()
        try {
            $stream = $entry.Open()
            try { $source.CopyTo($stream) } finally { $stream.Dispose() }
        } finally { $source.Dispose() }
    }
} finally { $archive.Dispose() }
$xap = "$dest/WP7Smoke.xap"
Move-Item -LiteralPath "$stage.xap" -Destination $xap -Force
Get-FileHash $xap | Format-List
