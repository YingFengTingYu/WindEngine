#requires -Version 7.3
param([string]$Configuration = 'Release')
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$out = Join-Path $root 'artifacts/tests/managed-d3d9'
$pack = "$root/tools/WindEngine.Pack/bin/$Configuration/net10.0/WindEngine.Pack.dll"
$probe = "$PSScriptRoot/bin/$Configuration/net10.0-windows/RenderEffectBlend.dll"
dotnet build "$root/tools/WindEngine.Pack" -c $Configuration -p:NuGetAudit=false -v:q
dotnet build "$PSScriptRoot/RenderEffectBlend.csproj" -c $Configuration -p:NuGetAudit=false -v:q

# Keep all generated effects out of the source tree. Test the existing mixed
# VS2/PS3 descriptors, then request each complete model via the new compiler.
foreach ($model in 'mixed', '2', '3') {
    $folder = Join-Path $out $model
    New-Item -ItemType Directory -Path $folder -Force | Out-Null
    foreach ($source in "$PSScriptRoot/ManagedShaders", "$PSScriptRoot/TwoTargets", "$root/src/animation/WindEngine.Animation.Spine/Shaders/SpineTwoColor") {
        $name = Split-Path $source -Leaf
        $descriptor = "$source.windfx.json"
        $output = "$folder/$name.windfx"
        if ($model -eq 'mixed') {
            dotnet $pack effect $descriptor $output --effect-target d3d9
        }
        else {
            $json = Get-Content -LiteralPath $descriptor -Raw | ConvertFrom-Json
            $json.Targets = @($json.Targets | Where-Object Backend -eq 'd3d9')
            if ($model -eq '2') {
                $json.Techniques = @($json.Techniques | Where-Object Name -NotIn 'IntLoop','Swap','Nested')
            }
            foreach ($target in $json.Targets) {
                $target.Compiler = 'slang-d3d9-managed'
                $target.Profile = $target.Profile.Substring(0, 3) + $model + '_0'
            }
            Copy-Item -LiteralPath "$source.slang" -Destination $folder -Force
            $descriptor = "$folder/$name.windfx.json"
            $json | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $descriptor -Encoding utf8NoBOM
            dotnet $pack effect $descriptor $output
        }
        if ([Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($output)).Contains('CTAB')) {
            throw "Unexpected FXC constant table in $output"
        }
    }
    Write-Host "Testing D3D9 $model"
    dotnet $probe Direct3D9 "--effects=$folder"
    if ($model -eq '2') {
        dotnet $probe Direct3D9 "--effects=$folder" --shader-checks --sm2
    }
    else {
        dotnet $pack effect "$root/tests/VitaSlang/Sample.windfx.json" "$folder/Sample.windfx" --effect-target d3d9
        dotnet $probe Direct3D9 "--effects=$folder" --shader-checks
    }
}
