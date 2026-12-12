param([string]$Configuration = 'Release')
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
Push-Location $repoRoot
try {
    node tools/fetch-fonts.mjs --verify
    if ($LASTEXITCODE) {
        throw 'Font verification failed.'
    }
    dotnet build tools/WindEngine.Pack -c $Configuration -p:NuGetAudit=false --disable-build-servers -v:q
    if ($LASTEXITCODE) {
        throw 'Resource compiler build failed.'
    }
    $compiler = "tools/WindEngine.Pack/bin/$Configuration/net10.0/WindEngine.Pack.dll"
    dotnet $compiler bundle assets/engine.pack.json assets/compiled/engine.catalog --code src/WindEngine/Resources/EngineResources.g.cs
    if ($LASTEXITCODE) {
        throw 'Engine resource build failed.'
    }
    dotnet $compiler bundle src/animation/WindEngine.Animation.Spine/spine.pack.json src/animation/WindEngine.Animation.Spine/compiled/spine.catalog --code src/animation/WindEngine.Animation.Spine/SpineResources.g.cs
    if ($LASTEXITCODE) {
        throw 'Spine resource build failed.'
    }
}
finally {
    Pop-Location
}
