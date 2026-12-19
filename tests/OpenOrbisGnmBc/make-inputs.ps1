#requires -Version 7.3
# Build inputs for a clean consumer project. The SDK sees only ordinary WindResource items.
param([Parameter(Mandatory)][string]$Directory)
$ErrorActionPreference = 'Stop'
$dir = [IO.Directory]::CreateDirectory($Directory).FullName
# 8x8 uncompressed 24-bit Targa, white, bottom-left origin.
[byte[]]$header = 0,0,2,0,0,0,0,0,0,0,0,0,8,0,8,0,24,0
[IO.File]::WriteAllBytes("$dir/white.tga", [byte[]]($header + (@(255) * (8 * 8 * 3))))
foreach ($kind in 'ufloat','sfloat') {
    $writer = [IO.BinaryWriter]::new([IO.File]::Create("$dir/$kind.pfm"))
    try {
        $writer.Write([Text.Encoding]::ASCII.GetBytes("PF`n8 8`n-1.0`n"))
        $red = if ($kind -eq 'sfloat') { -0.25 } else { 0.25 }
        for ($i = 0; $i -lt 64; ++$i) {
            $writer.Write([single]$red)
            $writer.Write([single]2.0)
            $writer.Write([single]0.5)
        }
    } finally { $writer.Dispose() }
}
$resources = foreach ($name in 'bc1','bc2','bc3','bc4','bc5','bc6h-ufloat','bc7','bc6h-sfloat') {
    $file = if ($name.StartsWith('bc6h-')) { $name.Substring(5) + '.pfm' } else { 'white.tga' }
    [ordered]@{
        id = $name.Replace('-', '_')
        group = 'textures'
        type = 'wind.image'
        source = $file
        properties = [ordered]@{ format = $name; mipmaps = 'true' }
    }
}
[ordered]@{
    package = 'packed'
    namespace = 'Test.Content'
    class = 'Textures'
    compress = $true
    resources = $resources
} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$dir/textures.pack.json" -Encoding utf8NoBOM
