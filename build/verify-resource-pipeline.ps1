param([string]$Version)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
if (!$Version) {
    $Version = ([xml](Get-Content (Join-Path $repoRoot 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
}
$consumer = Join-Path $repoRoot ('artifacts/resource-consumer-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $consumer | Out-Null
Set-Content (Join-Path $consumer 'Directory.Build.props') '<Project><PropertyGroup><ImplicitUsings>enable</ImplicitUsings></PropertyGroup></Project>' -Encoding utf8NoBOM
Set-Content (Join-Path $consumer 'Directory.Build.targets') '<Project />' -Encoding utf8NoBOM
Copy-Item -LiteralPath (Join-Path $repoRoot 'samples/Hello/examples/Hello.Resources/Program.cs') -Destination $consumer
Copy-Item -LiteralPath (Join-Path $repoRoot 'samples/Hello/examples/Hello.Resources/assets') -Destination $consumer -Recurse
# The game configuration, not the packaged engine's configuration, selects diagnostics.
Add-Content -LiteralPath (Join-Path $consumer 'Program.cs') -Encoding utf8NoBOM -Value @'

if (args is [var expected])
{
    if (manager.DiagnosticsLevel.ToString() != expected)
        throw new Exception($"Expected {expected} but got {manager.DiagnosticsLevel}.");
    var loaded = game.Settings.CaptureResidency();
    if ((loaded.Statistics.LoadCount > 0) != (expected != "Off") ||
        (manager.CaptureLeases().Length > 0) != (expected == "Detailed"))
        throw new Exception($"Unexpected diagnostics for {expected}.");
    Console.WriteLine($"PASS resource diagnostics {expected}");
}
'@
$projectText = [IO.File]::ReadAllText((Join-Path $repoRoot 'samples/Hello/examples/Hello.Resources/Hello.Resources.csproj'))
$projectText = [regex]::Replace($projectText, '<WindEngineVersion>.*?</WindEngineVersion>', "<WindEngineVersion>$Version</WindEngineVersion>")
$project = Join-Path $consumer 'Consumer.csproj'
[IO.File]::WriteAllText($project, $projectText, [Text.UTF8Encoding]::new($false))
function Build-Consumer {
    dotnet build $project -p:NuGetAudit=false --disable-build-servers -v:q
    if ($LASTEXITCODE) {
        throw 'Resource consumer build failed.'
    }
}
Build-Consumer
$catalog = Join-Path $consumer 'obj/Debug/net10.0/wind/assets/Demo.game.catalog'
$first = (Get-Item -LiteralPath $catalog).LastWriteTimeUtc
Build-Consumer
if ((Get-Item -LiteralPath $catalog).LastWriteTimeUtc -ne $first) {
    throw 'Unchanged resources were rebuilt.'
}
$name = @(Get-Content -LiteralPath "$catalog.files")[0]
$bundle = Join-Path (Split-Path $catalog) $name
Remove-Item -LiteralPath $bundle
Build-Consumer
if ((Get-FileHash -LiteralPath $bundle).Hash.ToLowerInvariant() -ne $name.Split('.')[0]) {
    throw 'A missing bundle was not regenerated correctly.'
}
$first = (Get-Item -LiteralPath $catalog).LastWriteTimeUtc
$extra = Join-Path $consumer 'assets/inventory-probe.txt'
Set-Content -LiteralPath $extra 'inventory addition' -Encoding utf8NoBOM
Build-Consumer
$second = (Get-Item -LiteralPath $catalog).LastWriteTimeUtc
if ($second -ne $first) {
    throw 'Adding an unrelated file invalidated a resource manifest.'
}
Remove-Item -LiteralPath $extra
Build-Consumer
if ((Get-Item -LiteralPath $catalog).LastWriteTimeUtc -ne $second) {
    throw 'Removing an unrelated file invalidated a resource manifest.'
}
$expansion = Join-Path (Split-Path $catalog) 'Demo.expansion.catalog'
$otherTime = (Get-Item -LiteralPath $expansion).LastWriteTimeUtc
$deletedSource = Join-Path $consumer 'assets/settings.json'
$original = [IO.File]::ReadAllBytes($deletedSource)
$cache = Join-Path $consumer 'obj/wind/cache'
$entries = @(Get-ChildItem -LiteralPath $cache -Recurse -File -Filter '*.wcache')
[IO.File]::AppendAllText($deletedSource, ' ')
Build-Consumer
if ((Get-Item -LiteralPath $catalog).LastWriteTimeUtc -le $second -or
    (Get-Item -LiteralPath $expansion).LastWriteTimeUtc -ne $otherTime -or
    @(Get-ChildItem -LiteralPath $cache -Recurse -File -Filter '*.wcache').Count -ne ($entries.Count + 1)) {
    throw 'A changed file must invalidate only its own cache entry and catalog.'
}
try {
    Remove-Item -LiteralPath $deletedSource
    dotnet build $project -p:NuGetAudit=false --disable-build-servers -v:q > (Join-Path $consumer 'expected-missing-input.log') 2>&1
    if ($LASTEXITCODE -eq 0) {
        throw 'A missing declared source silently reused stale output.'
    }
}
finally {
    [IO.File]::WriteAllBytes($deletedSource, $original)
}
Build-Consumer
dotnet run --project $project --no-build -- Basic
if ($LASTEXITCODE) {
    throw 'External resource execution failed.'
}
foreach ($mode in 'Off', 'Detailed', 'Off') {
    $override = @(if ($mode -ne 'Off') { "-p:WindEngineResourceDiagnostics=$mode" })
    dotnet build $project -c Release -p:PublishAot=false --no-restore -v:q @override
    if ($LASTEXITCODE) { throw "Consumer build failed for $mode." }
    dotnet (Join-Path $consumer 'bin/Release/net10.0/Consumer.dll') $mode
    if ($LASTEXITCODE) { throw "Consumer diagnostics mismatch for $mode." }
}
$published = Join-Path $consumer 'published'
dotnet publish $project -c Debug --no-build -o $published -v:q
if ($LASTEXITCODE) { throw 'Consumer publish failed.' }
foreach ($pair in @(
    @('Demo.game.catalog', $catalog),
    @('Demo.expansion.catalog', (Join-Path $consumer 'obj/Debug/net10.0/wind/assets/Demo.expansion.catalog')),
    @('engine.catalog', (Join-Path $repoRoot 'assets/compiled/engine.catalog'))
)) {
    $asset = Join-Path $published "wind-assets/$($pair[0])"
    if ((Get-FileHash $asset).Hash -ne (Get-FileHash $pair[1]).Hash) {
        throw "Published resource differs from the packed source: $asset"
    }
}
foreach ($name in 'Consumer', 'WindEngine') {
    $file = [IO.File]::OpenRead((Join-Path $published "$name.dll"))
    try {
        $pe = [Reflection.PortableExecutable.PEReader]::new($file)
        try {
            $metadata = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
            foreach ($handle in $metadata.ManifestResources) {
                $resource = $metadata.GetString($metadata.GetManifestResource($handle).Name)
                if ($resource.EndsWith('.catalog') -or $resource.EndsWith('.bundle')) { throw "$name still embeds $resource" }
            }
        } finally { $pe.Dispose() }
    } finally { $file.Dispose() }
}
dotnet (Join-Path $published 'Consumer.dll')
if ($LASTEXITCODE) { throw 'Published resource execution failed.' }
$desktopDir = Join-Path (Split-Path $consumer) ((Split-Path $consumer -Leaf) + '-desktop')
$desktopArgs = @('publish', $project, '-r', 'win-x64', '--self-contained', 'false', '-p:UseAppHost=false', '-p:PublishAot=false',
    '-p:NuGetAudit=false', '-o', $desktopDir, '-v:q')
foreach ($archive in @($true,$false,$true)) {
    $overrides = @(if (!$archive) { '-p:WindEnginePublishContentArchive=false' })
    dotnet @desktopArgs @overrides
    if ($LASTEXITCODE) { throw 'Desktop publish failed.' }
    $loose = @(Get-ChildItem -LiteralPath (Join-Path $desktopDir 'wind-assets') -Filter '*.catalog' -File -ErrorAction SilentlyContinue)
    if ((Test-Path -LiteralPath (Join-Path $desktopDir 'Game.content')) -ne $archive -or
        $loose.Count -ne $(if ($archive) { 0 } else { 3 })) { throw 'Incorrect desktop asset layout after republish.' }
    if ($IsWindows -or $IsLinux) {
        dotnet (Join-Path $desktopDir 'Consumer.dll')
        if ($LASTEXITCODE) { throw 'Published desktop resources failed to load.' }
    }
}
$assets = Get-Content (Join-Path $consumer 'obj/project.assets.json') -Raw | ConvertFrom-Json
if (@($assets.libraries.PSObject.Properties | Where-Object { $_.Value.type -ne 'package' }).Count) {
    throw 'A source-project dependency escaped into the isolated consumer.'
}

# Probe RID selection without requiring a matching runtime pack on the SDK machine.
foreach ($rid in 'linux-x64', 'freebsd-x64', 'freebsd.13-arm64', 'openbsd-x64', 'netbsd-x64', 'haiku-x64', 'osx-x64', 'browser-wasm') {
    $enabled = dotnet msbuild $project -nologo "-p:RuntimeIdentifier=$rid" -getProperty:WindEnginePublishContentArchive
    if ($LASTEXITCODE -or (($enabled -eq 'true') -ne ($rid -notin 'osx-x64', 'browser-wasm'))) {
        throw "Unexpected content archive default for $rid."
    }
}

# A platform package can identify a RID-less entry point, including Haiku's hosted DLL.
foreach ($platform in 'FreeBSD', 'OpenBSD', 'NetBSD', 'Haiku') {
    $package = "WindEngine.Platforms.$platform"
    if (!(Test-Path -LiteralPath "$repoRoot/artifacts/packages/$package.$Version.nupkg")) { continue }
    $reference = "<PackageReference Include=`"$package`" Version=`"$Version`" />"
    [IO.File]::WriteAllText($project, $projectText.Replace('</Project>', "<ItemGroup>$reference</ItemGroup></Project>"))
    $options = @()
    if ($platform -eq 'Haiku') {
        $options = @('-p:OutputType=Library', '-p:EnableDynamicLoading=true', '-p:EnableDefaultCompileItems=false')
    }
    $out = "$desktopDir-$platform"
    dotnet publish $project -c Debug -p:NuGetAudit=false -p:UseAppHost=false -o $out -v:q @options
    if ($LASTEXITCODE -or !(Test-Path -LiteralPath "$out/Game.content") -or
        (Get-ChildItem -LiteralPath "$out/wind-assets" -File -ErrorAction SilentlyContinue | Where-Object Extension -in '.catalog', '.bundle')) {
        throw "Incorrect RID-less $platform publish layout."
    }
    if ($platform -ne 'Haiku') {
        dotnet "$out/Consumer.dll"
        if ($LASTEXITCODE) { throw "Failed to load $platform content." }
    }
}
Write-Output "PASS: isolated NuGet build, incremental resources, portable and desktop publishing, archive/loose transitions and typed resource loads. $consumer"
