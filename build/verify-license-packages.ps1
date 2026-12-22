param(
    [string]$Version,
    [string]$Feed = "$PSScriptRoot/../artifacts/packages"
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
if (!$Version) {
    $Version = ([xml](Get-Content (Join-Path $repoRoot 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
}
$net8And10 = 'WindEngine.Graphics.SDLGPU', 'WindEngine.Hosts.Avalonia', 'WindEngine.ResourcePacks'
$multiTargetPackages = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'multi-target-packages.txt')
$portablePlatformPackages = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'portable-platform-packages.txt')
$classicMonoPlatformPackages = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'classic-mono-platform-packages.txt')
# Workload TFMs can contain the normalized SDK platform version (e.g. vita1.0).
$specialFrameworks = @{
    'WindEngine.Hosts.SDL3' = 'net10\.0'
    'WindEngine.Graphics.Gxm' = 'net11\.0-vita(?:\d+(?:\.\d+)*)?'
    'WindEngine.Platforms.Vita.Homebrew' = 'net11\.0-vita(?:\d+(?:\.\d+)*)?'
    'WindEngine.Platforms.Switch.Homebrew' = 'net11\.0-libnx(?:\d+(?:\.\d+)*)?'
    'WindEngine.Graphics.Gnm' = 'net11\.0'
    'WindEngine.Platforms.PS4.Homebrew' = 'net11\.0-openorbis(?:\d+(?:\.\d+)*)?'
    'WindEngine.Platforms.iOS.Legacy' = 'net11\.0-ioslegacy(?:\d+(?:\.\d+)*)?'
    'WindEngine.Platforms.visionOS' = 'net11\.0-visionos(?:\d+(?:\.\d+)*)?'
    'WindEngine.Platforms.Tizen' = 'net8\.0-tizen10\.0'
}
$manifest = Get-Content (Join-Path $repoRoot 'licenses/packages.json') -Raw | ConvertFrom-Json -AsHashtable
Add-Type -AssemblyName System.IO.Compression.FileSystem
$packages = @(Get-ChildItem -LiteralPath $Feed -File -Filter "*.$Version.nupkg" -Exclude "ManagedILInterpreter.$Version.nupkg")
if ($packages.Count -eq 0) {
    throw "No local packages for $Version."
}
foreach ($package in $packages) {
    $name = $package.Name.Substring(0, $package.Name.Length - ".$Version.nupkg".Length)
    $expected = [Collections.Generic.Dictionary[string, string]]::new([StringComparer]::Ordinal)
    $baseName = $name -creplace '^(WindEngine\.(?:Build|Pack))\.(?:win|linux|osx)-(?:x64|arm64)$', '$1'
    $policy = $manifest.packages[$baseName]
    $components = @($policy.components)
    foreach ($bundle in $policy.bundles) {
        $components += $manifest.packages[$bundle].components
    }
    foreach ($component in ($components | Sort-Object -Unique)) {
        foreach ($file in $manifest.components[$component]) {
            $expected["licenses/$component/$([IO.Path]::GetFileName($file.file))"] = $file.sha256
        }
    }
    if ($name -match '^WindEngine\.Publish\.(linux-.+)$') {
        # Publish SDKs package a toolchain. Its license list comes from the same
        # manifests as prepare-syslib.py, independently of the managed packages.
        $rid = $Matches[1]
        $tools = Join-Path $repoRoot 'tools/WindEngine.Publish'
        $sources = Get-Content "$tools/syslibs.json" -Raw | ConvertFrom-Json -AsHashtable
        if (!$sources.Contains($rid)) { throw "Unknown publish target $rid." }
        $texts = Get-Content "$tools/licenses.json" -Raw | ConvertFrom-Json -AsHashtable
        $libc = if ($rid -like 'linux-musl-*') { 'musl' } else { 'glibc' }
        foreach ($path in $texts.Keys) {
            if ($path.Split('/')[0] -in 'gcc', $libc) {
                $expected["licenses/syslib/$path"] = $texts[$path].sha256
            }
        }
        # An empty hash denotes a notice extracted from a pinned archive.
        foreach ($source in $sources[$rid]) {
            foreach ($path in $source.files.Values) {
                if ($path -like 'licenses/*') { $expected["licenses/syslib/" + $path.Substring('licenses/'.Length)] = '' }
            }
        }
        $expected['licenses/llvm/LICENSE.TXT'] = ''
        if ($rid -match '-(riscv64|loongarch64)$') {
            $expected['licenses/dotnet/LICENSE.TXT'] = ''
            $expected['licenses/dotnet/THIRD-PARTY-NOTICES.TXT'] = ''
        }
    }
    $archive = [IO.Compression.ZipFile]::OpenRead($package.FullName)
    try {
        if ($baseName -in 'WindEngine.Build','WindEngine.Pack' -and
            ($archive.Entries.FullName -match '/wind-assets/')) {
            throw "Duplicate engine assets in $name."
        }
        $actual = @($archive.Entries | Where-Object { $_.FullName.StartsWith('licenses/', [StringComparison]::Ordinal) })
        if ($actual.Count -ne $expected.Count) {
            throw "$name has unexpected license files: $($actual.Count), expected $($expected.Count)."
        }
        $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        foreach ($entry in $actual) {
            if (!$seen.Add($entry.FullName) -or !$entry.Length) { throw "$name contains a duplicate or empty license $($entry.FullName)." }
            if (!$expected.ContainsKey($entry.FullName)) {
                throw "$name contains unrelated license $($entry.FullName)."
            }
            if (!$expected[$entry.FullName]) { continue }
            $stream = $entry.Open()
            try {
                $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)).ToLowerInvariant()
            }
            finally {
                $stream.Dispose()
            }
            if ($hash -cne $expected[$entry.FullName]) {
                throw "$name changed license $($entry.FullName)."
            }
        }
        if ($specialFrameworks.ContainsKey($name)) {
            $pattern = '^lib/' + $specialFrameworks[$name] + '/' + [regex]::Escape($name) + '\.dll$'
            $assemblies = @($archive.Entries | Where-Object { $_.FullName -match '^lib/.+\.dll$' })
            if ($assemblies.Count -ne 1 -or $assemblies[0].FullName -cnotmatch $pattern) {
                throw "Unexpected framework or missing assembly in $name (expected $pattern)"
            }
        }
        if ($name -eq 'WindEngine.Graphics.Xna') {
            # The standalone phone package supplies every managed XAP dependency except the game and host.
            $manifestPath = Join-Path $repoRoot 'tests/WP7Smoke/AppManifest.xml'
            $parts = ([xml](Get-Content -LiteralPath $manifestPath -Raw)).Deployment.'Deployment.Parts'.AssemblyPart
            $phoneLibraries = $parts.Source | Where-Object { $_ -notin 'WP7Smoke.dll', 'WindEngine.Platforms.WP7.dll' } |
                ForEach-Object { "lib/wp71/$_" }
            $dlls = @($archive.Entries.FullName | Where-Object { $_ -like '*.dll' })
            if (!$archive.GetEntry("build/wp71/$name.props") -or (Compare-Object $phoneLibraries $dlls -CaseSensitive)) {
                throw "Unexpected WP7 runtime or missing SDK settings in $name."
            }
        }
        # PS4 gets its native build targets from WindEngine.Graphics.Gnm.
        if ($name -in 'WindEngine.Platforms.Switch.Homebrew','WindEngine.Platforms.Vita.Homebrew','WindEngine.Graphics.Gnm' -and
            !$archive.GetEntry("buildTransitive/$name.targets")) {
            throw "Missing buildTransitive/$name.targets in $name."
        }
        if ($name -in $multiTargetPackages -or $name -in $net8And10) {
            $frameworks = @('net8.0', 'net10.0')
            if ($name -in $multiTargetPackages) { $frameworks += 'netstandard2.1' }
            foreach ($framework in $frameworks) {
                if (!$archive.GetEntry("lib/$framework/$name.dll")) {
                    throw "$name is missing its $framework assembly."
                }
            }
        }
        if ($name -in $portablePlatformPackages) {
            foreach ($framework in 'netstandard2.1', 'net10.0') {
                if (!$archive.GetEntry("lib/$framework/$name.dll")) {
                    throw "$name is missing its $framework assembly."
                }
            }
        }
        if ($name -in $classicMonoPlatformPackages) {
            $assemblies = @($archive.Entries | Where-Object { $_.FullName -match '^lib/.+\.dll$' })
            if ($assemblies.Count -ne 1 -or $assemblies[0].FullName -cne "lib/netstandard2.1/$name.dll") {
                throw "$name must contain exactly its netstandard2.1 assembly."
            }
            foreach ($entry in $archive.Entries) {
                if ($entry.FullName -match '(^runtimes/|\.(?:so(?:\.\d+)*|dylib|exe|a|lib)$)' -or
                    ($entry.FullName -match '\.dll$' -and $entry.FullName -cne "lib/netstandard2.1/$name.dll")) {
                    throw "$name includes an unexpected runtime binary: $($entry.FullName)."
                }
            }
        }
        foreach ($entry in $archive.Entries) {
            if ($entry.FullName -match '^lib/net(?!10\.)' -and
                !($specialFrameworks.ContainsKey($name) -and $entry.FullName -cmatch ('^lib/' + $specialFrameworks[$name] + '/')) -and
                !($name -in $net8And10 -and $entry.FullName -cmatch '^lib/net8\.0/') -and
                !($name -in $multiTargetPackages -and $entry.FullName -cmatch '^lib/(?:net8\.0|netstandard2\.1)/') -and
                !(($name -in $portablePlatformPackages -or $name -in $classicMonoPlatformPackages) -and $entry.FullName -cmatch '^lib/netstandard2\.1/')) {
                throw "Unexpected library target in $name : $($entry.FullName)"
            }
            if ($entry.FullName -match '^tools/.+/licenses/') {
                throw "Duplicated tool license tree in $name."
            }
        }
    }
    finally {
        $archive.Dispose()
    }
}
Write-Output "PASS: $($packages.Count) packages contain only their declared license increments and expected library targets."
