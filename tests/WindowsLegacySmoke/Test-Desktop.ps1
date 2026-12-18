param([switch]$D3D10Levels)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = (Resolve-Path "$PSScriptRoot/../..").Path
if ($D3D10Levels) {
    $effects = "$root/artifacts/windows-legacy/effects/effects.catalog"
    dotnet run --project "$root/tools/WindEngine.Pack" -c Release -- bundle "$root/tests/RenderEffectBlend/GraphicsEffects.pack.json" $effects --effect-target d3d10
    if ($LASTEXITCODE) { throw 'Could not build the D3D10 test effect bundle' }
}
foreach ($arch in 'x86', 'x64') {
    # Keep the two PE entry points in distinct intermediate and output directories.
    $stage = "$root/artifacts/windows-legacy/smoke-$arch"
    dotnet build "$PSScriptRoot/WindowsLegacySmoke.csproj" -c Release "-p:PlatformTarget=$arch" --artifacts-path $stage
    if ($LASTEXITCODE) { throw "Windows.Legacy build failed for $arch" }
    $dir = "$stage/bin/WindowsLegacySmoke/release"
    foreach ($name in 'WindEngine', 'WindEngine.Graphics.Direct3D8', 'WindEngine.Graphics.Direct3D9', 'WindEngine.Graphics.Direct3D10', 'WindEngine.Graphics.OpenGL', 'WindEngine.Platforms.Windows.Legacy',
        'ILBackport.Desktop', 'Legacy', 'ZstdSharp', 'StbImageSharp', 'StbTrueTypeSharp',
        'NLayer', 'Markdig', 'System.Text.Json', 'System.Text.Encodings.Web', 'Microsoft.Bcl.AsyncInterfaces',
        'System.Memory', 'System.IO.Pipelines') {
        $file = Join-Path $dir "$name.dll"
        if (!(Test-Path -LiteralPath $file)) { throw "Missing $file" }
        $stream = [IO.File]::OpenRead($file)
        try {
            $reader = [System.Reflection.PortableExecutable.PEReader]::new($stream)
            try {
                $headers = $reader.PEHeaders
                if ($headers.CoffHeader.Machine -ne 'I386' -or ($headers.CorHeader.Flags -band 2)) {
                    throw "Expected an AnyCPU assembly at $file"
                }
            } finally { $reader.Dispose() }
        } finally { $stream.Dispose() }
    }
    if (Test-Path -LiteralPath "$dir/ILBackport.Zstd.dll") { throw 'Unexpected legacy Zstd substitute' }
    foreach ($file in 'wind-assets/engine.catalog', 'licenses/DotNet/THIRD-PARTY-NOTICES.TXT',
        'licenses/ZstdSharp/LICENSE', 'licenses/Noto/NotoSansCJK-OFL.txt', 'licenses/ILBackport/LICENSE.txt') {
        if (!(Test-Path -LiteralPath "$dir/$file")) { throw "Missing $file" }
    }
    $bits = if ($arch -eq 'x86') { 32 } else { 64 }
    $probeArgs = @($bits)
    $system32 = if ([Environment]::Is64BitOperatingSystem) { "SysWOW64" } else { "System32" }
    if ($arch -eq 'x86' -and (Test-Path -LiteralPath "$env:WINDIR/$system32/d3d8.dll")) {
        $probeArgs += '--d3d8'
    }
    & "$dir/WindowsLegacySmoke.exe" @probeArgs
    if ($LASTEXITCODE) { throw "Windows.Legacy smoke failed for $arch" }
    if (Test-Path -LiteralPath "$env:WINDIR/$system32/d3d10.dll") {
        if ($D3D10Levels) { & "$dir/WindowsLegacySmoke.exe" $bits --d3d10-levels $effects }
        else { & "$dir/WindowsLegacySmoke.exe" $bits --d3d10 }
        if ($LASTEXITCODE) { throw "Windows.Legacy D3D10 failed for $arch" }
    }
    $previous = $env:WINDENGINE_GL_FIXED_FUNCTION
    try {
        $env:WINDENGINE_GL_FIXED_FUNCTION = '0'
        & "$dir/WindowsLegacySmoke.exe" $bits --opengl --generic
        if ($LASTEXITCODE) { throw "Windows.Legacy OpenGL 1.1 failed for $arch" }
        foreach ($fixed in '0', '1') {
            $env:WINDENGINE_GL_FIXED_FUNCTION = $fixed
            & "$dir/WindowsLegacySmoke.exe" $bits --opengl
            if ($LASTEXITCODE) { throw "Windows.Legacy OpenGL failed for $arch (fixed=$fixed)" }
        }
    } finally { $env:WINDENGINE_GL_FIXED_FUNCTION = $previous }
}
