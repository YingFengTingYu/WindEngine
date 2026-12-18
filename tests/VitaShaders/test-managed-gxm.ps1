#requires -Version 7.3
param([Parameter(Mandatory)][string]$Vita3KPath)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$bin = "$root/artifacts/tests/managed-gxm/ManagedShaders.windfx"
$source = "$root/tests/RenderEffectBlend/ManagedShaders.windfx.json"
dotnet run --project $PSScriptRoot -c Release -p:NuGetAudit=false
dotnet run --project "$root/tools/WindEngine.Pack" -c Release -p:NuGetAudit=false -- effect $source $bin --effect-target gxm
dotnet run --project "$root/tests/VitaSlang" -c Release -p:NuGetAudit=false -p:VitaVerify=exit "-p:VitaShaderProbe=$bin" "-p:Vita3KPath=$Vita3KPath"
