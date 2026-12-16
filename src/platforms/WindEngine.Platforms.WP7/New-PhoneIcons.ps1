# Generate the standard WindPack composite once, then size it for the two WP7 shell slots.
[CmdletBinding(DefaultParameterSetName='Single')]
param(
    [Parameter(Mandatory)][string]$Destination,
    [Parameter(Mandatory,ParameterSetName='Single')][string]$Source,
    [Parameter(Mandatory,ParameterSetName='Layers')][string]$Background,
    [Parameter(Mandatory,ParameterSetName='Layers')][string]$Foreground
)
$ErrorActionPreference = 'Stop'
$project = "$PSScriptRoot/../../../tools/WindEngine.Pack"
[string[]]$inputs = if ($PSCmdlet.ParameterSetName -eq 'Layers') { '--layers', $Background, $Foreground } else { $Source }
$temp = New-Item -ItemType Directory -Path ([IO.Path]::Combine([IO.Path]::GetTempPath(), [IO.Path]::GetRandomFileName()))
try {
    dotnet run --project "$project/WindEngine.Pack.csproj" -c Release -- app-icon @inputs $temp.FullName png master
    if ($LASTEXITCODE) { throw 'WindPack icon compilation failed.' }
    Add-Type -AssemblyName System.Drawing
    $master = [Drawing.Image]::FromFile("$($temp.FullName)/master.png")
    try {
        foreach ($size in 62, 173) {
            $bitmap = [Drawing.Bitmap]::new($size, $size)
            $graphics = [Drawing.Graphics]::FromImage($bitmap)
            try {
                $graphics.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                $graphics.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::Half
                $graphics.DrawImage($master, 0, 0, $size, $size)
                $name = if ($size -eq 62) { 'Icon' } else { 'Background' }
                $bitmap.Save("$Destination/$name.png", [Drawing.Imaging.ImageFormat]::Png)
            } finally { $graphics.Dispose(); $bitmap.Dispose() }
        }
    } finally { $master.Dispose() }
} finally {
    if (Test-Path -LiteralPath "$($temp.FullName)/master.png") { Remove-Item -LiteralPath "$($temp.FullName)/master.png" }
    $temp.Delete()
}
