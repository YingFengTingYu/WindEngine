#requires -Version 7.3
param(
    [string]$Configuration = 'Release',
    [ValidateSet('Direct3D12','Vulkan')][string[]]$Backends = @('Direct3D12','Vulkan')
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$out = Join-Path $root 'artifacts/tests/offline-sdlgpu'
$pack = "$root/tools/WindEngine.Pack/bin/$Configuration/net10.0/WindEngine.Pack.dll"
$bin = "$PSScriptRoot/bin/$Configuration/net10.0"
$probe = "$out/runtime"
$native = "$probe/runtimes/win-x64/native"
New-Item -ItemType Directory -Path $native -Force | Out-Null
dotnet build "$root/tools/WindEngine.Pack" -c $Configuration -p:NuGetAudit=false -v:q
dotnet build "$PSScriptRoot/RenderEffectBlend.csproj" -c $Configuration -p:WindEngineTestTarget=sdl3 -p:NuGetAudit=false -v:q

# Do not copy the runtime compiler DLLs or the optional global NuGet probing paths.
# The probe also fails immediately if SDL_shadercross is requested by managed code.
Get-ChildItem -LiteralPath $bin -File |
    Where-Object Name -NotMatch 'dev\.json|\.pdb|dxil|dxcompiler|spirv-cross|shadercross' |
    Copy-Item -Destination $probe -Force
Copy-Item -LiteralPath "$bin/runtimes/win-x64/native/SDL3.dll" -Destination $native -Force
Copy-Item -LiteralPath "$bin/wind-assets" -Destination $probe -Recurse -Force
if (Get-ChildItem -LiteralPath $probe -Recurse -File | Where-Object Name -Match 'dxil|dxcompiler|spirv-cross|shadercross') {
    throw "Unexpected runtime shader tools under $probe"
}

foreach ($source in "$PSScriptRoot/ManagedShaders", "$PSScriptRoot/TwoTargets", "$PSScriptRoot/Compute",
    "$root/tests/VitaSlang/Sample", "$root/src/animation/WindEngine.Animation.Spine/Shaders/SpineTwoColor") {
    $name = Split-Path $source -Leaf
    dotnet $pack effect "$source.windfx.json" "$out/$name.windfx" --effect-target sdlgpu
}

# Verify format preference when the default Vulkan variant comes first in a common bundle.
$mixed = "$out/mixed"
New-Item -ItemType Directory -Path $mixed -Force | Out-Null
foreach ($name in 'TwoTargets','Compute') {
    $descriptor = Get-Content -Raw -LiteralPath "$PSScriptRoot/$name.windfx.json" | ConvertFrom-Json
    $descriptor.Targets = @($descriptor.Targets | Where-Object Backend -eq 'vulkan')
    $descriptor.Targets += @{ Backend = 'sdlgpu'; Format = 'spirv'; Compiler = 'slang-sdlgpu'; CodeKind = 'Binary' }
    $descriptor | ConvertTo-Json -Depth 24 | Set-Content -LiteralPath "$mixed/$name.windfx.json" -Encoding utf8NoBOM
    Copy-Item -Path "$PSScriptRoot/$name*.slang" -Destination $mixed -Force
    dotnet $pack effect "$mixed/$name.windfx.json" "$mixed/$name.windfx"
}
# Run the mixed graphics case against the same embedded Spine catalog shipped by the library.
foreach ($backend in $Backends) {
    Write-Host "Testing offline shaders on $backend"
    dotnet "$probe/RenderEffectBlend.dll" $backend "--effects=$out" --offline-only
    dotnet "$probe/RenderEffectBlend.dll" $backend "--effects=$out" --offline-only --shader-checks
    dotnet "$probe/RenderEffectBlend.dll" $backend "--effects=$out" --offline-only --compute
    dotnet "$probe/RenderEffectBlend.dll" $backend "--effects=$mixed" --offline-only --embedded-spine
    dotnet "$probe/RenderEffectBlend.dll" $backend "--effects=$mixed" --offline-only --compute

    Write-Host "Testing legacy WindFX on $backend"
    dotnet "$bin/RenderEffectBlend.dll" $backend
    dotnet "$bin/RenderEffectBlend.dll" $backend --compute
}
