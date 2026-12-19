[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $InputFile,
    [Parameter(Mandatory)] [string] $OutputFile,
    [int] $Width = 1280,
    [int] $Height = 720
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$bytes = [IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $InputFile).Path)
if ($bytes.Length -ne 4 * $Width * $Height) { throw "Unexpected RGBA8 image size." }
# GNM readbacks are RGBA. GDI+ expects BGRA for a 32-bit ARGB bitmap.
for ($offset = 0; $offset -lt $bytes.Length; $offset += 4) {
    $red = $bytes[$offset]
    $bytes[$offset] = $bytes[$offset + 2]
    $bytes[$offset + 2] = $red
}
$format = [Drawing.Imaging.PixelFormat]::Format32bppArgb
$bitmap = [Drawing.Bitmap]::new($Width, $Height, $format)
try {
    $region = [Drawing.Rectangle]::new(0, 0, $Width, $Height)
    $locked = $bitmap.LockBits($region, [Drawing.Imaging.ImageLockMode]::WriteOnly, $format)
    try {
        if ($locked.Stride -ne 4 * $Width) { throw 'Unexpected PNG encoder stride.' }
        [Runtime.InteropServices.Marshal]::Copy($bytes, 0, $locked.Scan0, $bytes.Length)
    }
    finally { $bitmap.UnlockBits($locked) }
    $bitmap.Save($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputFile), [Drawing.Imaging.ImageFormat]::Png)
}
finally { $bitmap.Dispose() }
