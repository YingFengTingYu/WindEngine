#requires -Version 7.3
param([string]$Configuration = 'Release', [switch]$WarpOnly, [switch]$X86)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$out = "$root/artifacts/tests/direct3d"
$pack = "$root/tools/WindEngine.Pack/bin/$Configuration/net10.0/WindEngine.Pack.dll"
$probe = "$PSScriptRoot/bin/$Configuration/net10.0-windows/RenderEffectBlend.dll"
# Keep the build tools on the SDK host. Only the executable under test switches architecture.
$runtime = if ($X86) { "${env:ProgramFiles(x86)}/dotnet/dotnet.exe" } else { 'dotnet' }
if ($X86 -and !(Test-Path -LiteralPath $runtime)) { throw 'Install the .NET 10 x86 runtime to run -X86.' }
$spine = "$root/src/animation/WindEngine.Animation.Spine/Shaders/SpineTwoColor"
dotnet build "$root/tools/WindEngine.Pack" -c $Configuration -v:q
dotnet build "$PSScriptRoot/RenderEffectBlend.csproj" -c $Configuration -v:q
New-Item -ItemType Directory -Path $out -Force | Out-Null

$saved = @{}
foreach ($api in 10, 11, 12) {
    foreach ($bound in 'MIN', 'MAX') {
        $name = "WINDENGINE_D3D$($api)_$($bound)_FEATURE_LEVEL"
        $saved[$name] = [Environment]::GetEnvironmentVariable($name)
    }
}
foreach ($name in 'WINDENGINE_D3D10_RUNTIME', 'WINDENGINE_D3D12_MAX_SHADER_MODEL', 'PVZ_D3D11_MAX_FEATURE_LEVEL') {
    $saved[$name] = [Environment]::GetEnvironmentVariable($name)
}
try {
    foreach ($name in $saved.Keys) { [Environment]::SetEnvironmentVariable($name, $null) }
    # Exercise the same seven graphics effects from a shared catalog and API-only bundles.
    $effects = "$PSScriptRoot/GraphicsEffects.pack.json"
    dotnet $pack bundle $effects "$out/effects.catalog"
    foreach ($api in 10, 11, 12) {
        $backend = "Direct3D$api"
        $dir = "$out/d3d$api"
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
        dotnet $pack bundle $effects "$dir/effects.catalog" --effect-target "d3d$api"
        dotnet $pack effect "$spine.windfx.json" "$dir/SpineTwoColor.windfx" --effect-target "d3d$api"
        dotnet $pack effect "$PSScriptRoot/TwoTargets.windfx.json" "$dir/TwoTargets.windfx" --effect-target "d3d$api"
        if ($api -ge 11) {
            dotnet $pack effect "$PSScriptRoot/Compute.windfx.json" "$dir/Compute.windfx" --effect-target "d3d$api"
            & $runtime $probe $backend --warp --compute "--effects=$dir"
        }
        if (!$WarpOnly) {
            & $runtime $probe $backend --levels "--effect-catalog=$out/effects.catalog"
            & $runtime $probe $backend --host
        }
        & $runtime $probe $backend --warp --levels "--effect-catalog=$dir/effects.catalog"
        & $runtime $probe $backend --warp --msaa
        & $runtime $probe $backend --warp "--effects=$dir"
        if ($api -lt 12) { & $runtime $probe $backend --warp --offscreen --fl9 "--effect-catalog=$out/effects.catalog" }
    }

    $env:WINDENGINE_D3D10_RUNTIME = '10.0'
    & $runtime $probe Direct3D10 --warp --level=10.0 "--effect-catalog=$out/d3d10/effects.catalog"
    if (!$WarpOnly) { & $runtime $probe Direct3D10 --level=10.0 "--effect-catalog=$out/effects.catalog" }
    & $runtime $probe Direct3D10 --warp --msaa
    [Environment]::SetEnvironmentVariable('WINDENGINE_D3D10_RUNTIME', $null)
    $env:WINDENGINE_D3D12_MAX_SHADER_MODEL = '5.1'
    & $runtime $probe Direct3D12 --level=11.0 --warp "--effect-catalog=$out/d3d12/effects.catalog"
    [Environment]::SetEnvironmentVariable('WINDENGINE_D3D12_MAX_SHADER_MODEL', $null)

    # Confirm less common profiles without shipping redundant variants in the game.
    foreach ($tier in 'sm_4_1', 'sm_5_1', 'sm_6_0') {
        $api = if ($tier -eq 'sm_4_1') { 10 } else { 12 }
        $format = if ($tier -eq 'sm_6_0') { 'dxil' } else { 'dxbc' }
        $dir = "$out/$tier"
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
        Copy-Item -LiteralPath "$spine.slang" -Destination $dir -Force
        Copy-Item -LiteralPath "$out/d3d$api/TwoTargets.windfx" -Destination $dir -Force
        $descriptor = Get-Content -LiteralPath "$spine.windfx.json" -Raw | ConvertFrom-Json
        $descriptor.Targets = @(@{Backend="d3d$api"; Format=$format; Target=$format; Profile=$tier; CodeKind='Binary'})
        $descriptor | ConvertTo-Json -Depth 16 | Set-Content -LiteralPath "$dir/tier.windfx.json" -Encoding utf8NoBOM
        dotnet $pack effect "$dir/tier.windfx.json" "$dir/SpineTwoColor.windfx" --effect-target "d3d$api"
        & $runtime $probe "Direct3D$api" --warp "--effects=$dir"
    }
} finally {
    foreach ($name in $saved.Keys) { [Environment]::SetEnvironmentVariable($name, $saved[$name]) }
}
