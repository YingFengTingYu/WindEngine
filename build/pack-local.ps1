param(
    [string]$Configuration = 'Release',
    [string]$Version,
    [string[]]$Platforms = @(),
    [ValidateSet('Avalonia','SDL2','SDL3')][string[]]$Hosts = @(),
    [switch]$IncludeHotfixILRuntime,
    [string]$OutputDirectory = "$PSScriptRoot/../artifacts/packages"
)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
# Selecting either group explicitly skips the defaults for both groups.
if (!$PSBoundParameters.ContainsKey('Platforms') -and !$PSBoundParameters.ContainsKey('Hosts')) {
    $Platforms = @('Windows', 'Linux', 'FreeBSD', 'NetBSD', 'OpenBSD', 'Haiku', 'Web', 'BilibiliToy', 'Android', 'Uwp', 'iOS', 'tvOS', 'MacCatalyst', 'macOS', 'OpenHarmony')
    $Hosts = @('Avalonia','SDL2','SDL3')
    if ([int]((dotnet --version).Split('.')[0]) -ge 11) {
        $Platforms += 'visionOS'
        # These workloads may be installed in separate SDK roots.
        $sdkRoot = Split-Path (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
        if (Test-Path "$sdkRoot/packs/NativeAOT.iOSLegacy.Sdk.net11.0/*/Sdk/Sdk.props") { $Platforms += 'iOS.Legacy' }
        if (Test-Path "$sdkRoot/packs/NativeAOT.OpenOrbis.Sdk/*/Sdk/Sdk.props") { $Platforms += 'PS4' }
        if (Test-Path "$sdkRoot/packs/NativeAOT.Libnx.Sdk") { $Platforms += 'Switch' }
        if (Test-Path "$sdkRoot/packs/NativeAOT.Vita.Sdk/*/Sdk/Sdk.props") { $Platforms += 'Vita' }
    }
}
if ($Platforms -contains 'WP7') {
    throw 'The WP7 host is source-only. For its standalone driver set WP71ReferenceAssemblies and run dotnet pack src/graphics/WindEngine.Graphics.Xna -c Release -o artifacts/packages.'
}
if ($Platforms -contains 'Windows.Legacy') {
    throw 'Windows.Legacy is source-only. See its platform README for ILBackport setup.'
}
if ('SDL' -in $Platforms -or 'SDL2' -in $Platforms -or 'SDL3' -in $Platforms -or 'Avalonia' -in $Platforms) {
    throw 'Use -Hosts Avalonia,SDL2,SDL3 and include only native platforms in -Platforms.'
}
if (!$Version) {
    $Version = ([xml](Get-Content (Join-Path $repoRoot 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
}
$feed = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $feed -Force | Out-Null
$projects = @('src/WindEngine/WindEngine.csproj')
$backends = @('Direct3D8', 'Direct3D9', 'Direct3D10', 'Direct3D11', 'Direct3D12', 'OpenGL', 'Vulkan', 'Metal', 'WebGPU', 'Deko3d')
# Accept both the short platform selectors and the full Homebrew project suffixes.
$Platforms = @($Platforms | ForEach-Object {
    if ($_ -in 'Switch', 'Vita', 'PS4') { "$_.Homebrew" } else { $_ }
} | Select-Object -Unique)
$ps4Only = $Platforms.Count -eq 1 -and $Platforms[0] -eq 'PS4.Homebrew' -and !$Hosts.Count
$vitaOnly = $Platforms.Count -eq 1 -and $Platforms[0] -eq 'Vita.Homebrew' -and !$Hosts.Count
$iosLegacyOnly = $Platforms.Count -eq 1 -and $Platforms[0] -eq 'iOS.Legacy' -and !$Hosts.Count
if ('SDL3' -in $Hosts) { $backends += 'SDLGPU' }
if ($vitaOnly -or $ps4Only) { $backends = @() }
if ('PS4.Homebrew' -in $Platforms) { $backends += 'Gnm' }
if ($iosLegacyOnly) { $backends = @('OpenGL') }
if ('Vita.Homebrew' -in $Platforms) { $backends += 'Gxm' }
foreach ($backend in $backends) {
    $projects += "src/graphics/WindEngine.Graphics.$backend/WindEngine.Graphics.$backend.csproj"
}
$applePlatforms = @($Platforms | Where-Object { $_ -in 'iOS', 'tvOS', 'MacCatalyst', 'macOS' })
$visionOnly = 'visionOS' -in $Platforms -and $applePlatforms.Count -eq 0
foreach ($platform in $Platforms) {
    $projects += "src/platforms/WindEngine.Platforms.$platform/WindEngine.Platforms.$platform.csproj"
}
foreach ($selectedHost in 'Avalonia', 'SDL2', 'SDL3') {
    if ($selectedHost -in $Hosts) {
        $projects += "src/hosts/WindEngine.Hosts.$selectedHost/WindEngine.Hosts.$selectedHost.csproj"
    }
}
# Dedicated workload CLIs can lack unrelated desktop and mobile SDKs.
if (!$vitaOnly -and !$iosLegacyOnly -and !$ps4Only) {
    $projects += 'tests/WindEngine.Testing/WindEngine.Testing.csproj'
    $projects += 'src/WindEngine.Build.Abstractions/WindEngine.Build.Abstractions.csproj'
    $projects += 'src/WindEngine.ResourcePacks/WindEngine.ResourcePacks.csproj'
    $projects += 'src/animation/WindEngine.Animation.Spine/WindEngine.Animation.Spine.csproj'
    $projects += 'src/models/WindEngine.Models/WindEngine.Models.csproj'
    $projects += 'src/particles/WindEngine.Particles.Cocos/WindEngine.Particles.Cocos.csproj'
    $projects += 'src/audio/WindEngine.Audio.Interactive/WindEngine.Audio.Interactive.csproj'
    $projects += 'src/audio/WindEngine.Audio.Tracker/WindEngine.Audio.Tracker.csproj'
    $projects += 'src/video/WindEngine.Video.Managed/WindEngine.Video.Managed.csproj'
    $projects += 'src/mod/WindEngine.Mod/WindEngine.Mod.csproj'
    $projects += 'src/mod/WindEngine.Mod.Lua/WindEngine.Mod.Lua.csproj'
    $projects += 'src/mod/WindEngine.Mod.JavaScript/WindEngine.Mod.JavaScript.csproj'
    $projects += 'src/mod/WindEngine.Mod.DotNet/WindEngine.Mod.DotNet.csproj'
    $projects += 'tools/WindEngine.Mod.Build/WindEngine.Mod.Build.csproj'
    $projects += 'tools/WindEngine.Animation.Spine.Build/WindEngine.Animation.Spine.Build.csproj'
    $projects += 'tools/WindEngine.Models.Build/WindEngine.Models.Build.csproj'
    $projects += 'tools/WindEngine.Audio.Interactive.Build/WindEngine.Audio.Interactive.Build.csproj'
    $projects += 'tools/WindEngine.Particles.Cocos.Build/WindEngine.Particles.Cocos.Build.csproj'
    $projects += 'tools/WindEngine.Shaders.Compiler/WindEngine.Shaders.Compiler.csproj'
    $projects += 'tools/WindEngine.Pack/WindEngine.Pack.csproj'
    $projects += 'tools/WindEngine.Shaders.Build/WindEngine.Shaders.Build.csproj'
}
$projects += 'tools/WindEngine.Build/WindEngine.Build.csproj'
foreach ($project in $projects) {
    $targetOptions = @()
    if ($visionOnly -and $project -match 'WindEngine\.Platforms\.visionOS\.csproj$') {
        $targetOptions += '-p:WindEngineVisionOSPublish=true'
    }
    dotnet pack (Join-Path $repoRoot $project) @targetOptions -c $Configuration -p:Version=$Version -p:NuGetAudit=false -o $feed -m:1 --disable-build-servers -v:q
    if ($LASTEXITCODE -ne 0) {
        throw "Packing failed: $project"
    }
}
if ($IncludeHotfixILRuntime) {
    & (Join-Path $PSScriptRoot 'pack-hotfix-ilruntime.ps1') -Version $Version -OutputDirectory $feed
}
Write-Output "Local feed: $feed"
