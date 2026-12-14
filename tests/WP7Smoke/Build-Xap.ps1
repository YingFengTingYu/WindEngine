param(
    [string]$PhoneRefs = $env:WP71ReferenceAssemblies
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (!$PhoneRefs) { throw "Supply -PhoneRefs or set WP71ReferenceAssemblies." }
$PhoneRefs = (Resolve-Path $PhoneRefs).Path
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$dest = "$root/artifacts/wp7"
$stage = (New-Item -ItemType Directory -Path "$dest/package-$([guid]::NewGuid().ToString('N'))").FullName
dotnet build "$PSScriptRoot/WP7Smoke.csproj" -c Release "-p:PhoneRefs=$PhoneRefs"
if ($LASTEXITCODE) { throw 'WP7.1 build failed' }
Copy-Item "$PSScriptRoot/AppManifest.xml","$PSScriptRoot/WMAppManifest.xml","$dest/phone/LICENSE" -Destination $stage
Copy-Item "$dest/phone/LICENSE.SharpZipLib.txt","$dest/phone/THIRD-PARTY.wp7.txt" $stage
$manifest = [xml](Get-Content "$stage/AppManifest.xml" -Raw)
$names = foreach ($item in $manifest.Deployment.'Deployment.Parts'.AssemblyPart) {
    $file = $item.Source
    Copy-Item "$PSScriptRoot/bin/Release/wp71/$file" $stage
    [IO.Path]::GetFileNameWithoutExtension($file)
}
$package = dotnet msbuild "$PSScriptRoot/WP7Smoke.csproj" "-p:PhoneRefs=$PhoneRefs" -getProperty:PkgILBackport_Build
if ($LASTEXITCODE -or !$package) { throw 'ILBackport.Build restore failed' }
$tool = "$package/tools/net10.0/ILBackport.dll"
dotnet $tool verify $stage $PhoneRefs @names
if ($LASTEXITCODE) { throw 'Invalid WP7 SDK reference or unsafe IL' }

# Generate the two static launcher icons on the build machine.
Add-Type -AssemblyName System.Drawing
foreach ($size in 62, 173) {
    $bitmap = [System.Drawing.Bitmap]::new($size, $size)
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $g.Clear([System.Drawing.Color]::FromArgb(16,32,48))
        foreach ($i in 0..4) {
            $h = @(24,44,66,32,52)[$i] * $size / 100
            $g.FillRectangle([System.Drawing.Brushes]::Turquoise, [float](($i * 15 + 15) * $size / 100),
                [float](($size-$h)/2), [float]($size/10), [float]$h)
        }
        $name = if ($size -eq 62) { 'Icon' } else { 'Background' }
        $bitmap.Save("$stage/$name.png", [System.Drawing.Imaging.ImageFormat]::Png)
    } finally { $g.Dispose(); $bitmap.Dispose() }
}
[IO.Compression.ZipFile]::CreateFromDirectory($stage, "$stage.xap")
$xap = "$dest/WP7Smoke.xap"
Move-Item -LiteralPath "$stage.xap" -Destination $xap -Force
Get-FileHash $xap | Format-List
