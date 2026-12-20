param([string]$Configuration = 'Release')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$targets = Join-Path $root 'tools/WindEngine.Build/buildTransitive/WindEngine.Build.targets'
$pack = Join-Path $root "tools/WindEngine.Pack/bin/$Configuration/net10.0/WindEngine.Pack.dll"
dotnet build "$root/tools/WindEngine.Pack" -c $Configuration -p:NuGetAudit=false -v:q
if ($LASTEXITCODE) { throw 'Failed to build windpack.' }
$work = Join-Path $root ('artifacts/tests/resource-profiles-' + [Guid]::NewGuid().ToString('N'))
$client = Join-Path $work 'client'
$entry = Join-Path $work 'entry'
New-Item -ItemType Directory -Path $client, $entry | Out-Null
Set-Content "$work/Directory.Build.props" @"
<Project>
    <PropertyGroup>
        <TargetFramework>net10.0</TargetFramework>
        <WindEnginePackDll>$pack</WindEnginePackDll>
        <WindEngineResourceReport>true</WindEngineResourceReport>
        <WindEngineResourceCacheLimitMiB>16</WindEngineResourceCacheLimitMiB>
        <WindEngineResourceTextureBudgetMiB>8</WindEngineResourceTextureBudgetMiB>
    </PropertyGroup>
</Project>
"@
Set-Content "$work/Directory.Build.targets" '<Project />'
Set-Content "$client/Library.csproj" @"
<Project Sdk="Microsoft.NET.Sdk">
    <ItemGroup>
        <Reference Include="WindEngine" HintPath="$(Split-Path $pack)/WindEngine.dll" Private="false" />
        <WindResource Include="data.json" LogicalName="Data.catalog" />
        <WindResource Include="other.json" LogicalName="Other.catalog" />
    </ItemGroup>
    <Import Project="$targets" />
    <Target Name="TestPlatform" BeforeTargets="WindEnginePrepareResources">
        <Error Condition="'`$(WindEngineAppPlatform)' != '' or '`$(TestForwarding)' != 'yes'" Text="App metadata leaked, or project reference properties were lost." />
    </Target>
</Project>
"@
Set-Content "$entry/Entry.csproj" @"
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <WindEngineAppPlatform>android</WindEngineAppPlatform>
        <WindEngineResourceJobs>3</WindEngineResourceJobs>
        <WindEngineResourceBuildMemoryMiB>2</WindEngineResourceBuildMemoryMiB>
    </PropertyGroup>
    <ItemGroup>
        <ProjectReference Include="../client/Library.csproj" AdditionalProperties="TestForwarding=yes" />
        <None Include="../external/*.catalog;../external/*.bundle" Link="wind-assets/%(Filename)%(Extension)" CopyToPublishDirectory="Always" />
    </ItemGroup>
    <Import Project="$targets" />
</Project>
"@
Set-Content "$entry/wind.profiles.json" '{"profiles":{"mobile":{},"android":{"inherits":"mobile"},"desktop":{}}}'
Set-Content "$client/data.json" @'
{"package":"demo","namespace":"Demo","class":"Data","userPacks":{"gameId":"demo","resourceApiVersion":1,"groups":["ui"]},"resources":[
    {"id":"Item","type":"wind.binary","group":"data","source":"default.dat","overrides":{"mobile":{"source":"phone.dat"}}},
    {"id":"Star","type":"wind.image","group":"ui","source":"star.png"}
]}
'@
Set-Content "$client/other.json" '{"package":"other","namespace":"Demo","class":"Other","resources":[{"id":"Prop","type":"wind.binary","group":"settings","source":"other.dat"}]}'
Copy-Item -LiteralPath "$root/samples/PackStudio/Game/Star.png" -Destination "$client/star.png"
Set-Content "$client/default.dat" 'desktop'
Set-Content "$client/phone.dat" 'mobile1'
Set-Content "$client/other.dat" 'other'
$wind = "$client/obj/Debug/net10.0/wind"
function Build-WindProfile([string]$profile = '') {
    $options = @()
    if ($profile) { $options += "-p:WindEngineResourceProfile=$profile" }
    dotnet build "$entry/Entry.csproj" -v:q -p:NuGetAudit=false @options | Out-Host
    if ($LASTEXITCODE) { throw 'Failed to build the entry and resource library.' }
    $variant = if ($profile) { "profile-$profile" } else { 'platform-android' }
    $catalog = "$wind/$variant/assets/Data.catalog"
    $hash = (Get-FileHash $catalog).Hash
    if ((Get-FileHash "$entry/bin/Debug/net10.0/wind-assets/Data.catalog").Hash -ne $hash) {
        throw "Copied the wrong catalog for $variant"
    }
    return $hash
}
$android = Build-WindProfile
$mobile = Build-WindProfile mobile
$desktop = Build-WindProfile desktop
if ($android -ne $mobile -or $desktop -eq $mobile) { throw 'Shared profile or inherited source selection failed.' }
$data = "$wind/platform-android/assets/Data.catalog"
$other = "$wind/platform-android/assets/Other.catalog"
$report = Get-Content "$data.report.json" -Raw | ConvertFrom-Json
if (($report.profiles -join '/') -ne 'mobile/android' -or $report.resources[0].source -ne 'phone.dat') {
    throw 'Incorrect report or profile chain.'
}
if (Test-Path "$entry/bin/Debug/net10.0/wind-assets/Data.catalog.report.json") {
    throw 'Published a build-only report.'
}
if ($report.textureMemory.total.budgetBytes -ne 8MB -or $report.textureMemory.total.estimatedBytes -le 0) {
    throw 'Missing texture metrics or MSBuild budget.'
}
if ($report.compilation.jobs -ne 3 -or $report.compilation.budgetBytes -ne 2MB -or $report.compilation.peakReservedBytes -gt 2MB) {
    throw 'MSBuild did not pass the compilation memory limit.'
}
$before = (Get-Item $data).LastWriteTimeUtc
$untouched = (Get-Item $other).LastWriteTimeUtc
if ((Build-WindProfile) -ne $android -or (Get-Item $data).LastWriteTimeUtc -ne $before) {
    throw 'Switching back to Android failed to reuse its catalog.'
}
# Damage a generated bundle, then the catalog and file list separately. Preserve
# timestamps to ensure the repair is caused by content checks.
$bundleName = Get-Content "$data.files" | Select-Object -First 1
$bundle = Join-Path (Split-Path $data) $bundleName
foreach ($path in $bundle, $data, "$data.files") {
    $original = (Get-FileHash $path).Hash
    $time = (Get-Item $path).LastWriteTimeUtc
    $bytes = [IO.File]::ReadAllBytes($path)
    $bytes[0] = $bytes[0] -bxor 1
    [IO.File]::WriteAllBytes($path, $bytes)
    [IO.File]::SetLastWriteTimeUtc($path, $time)
    if ((Build-WindProfile) -ne $android -or (Get-FileHash $path).Hash -ne $original -or
        (Get-Item $other).LastWriteTimeUtc -ne $untouched) {
        throw "Failed selective repair of $path"
    }
}
if ((Get-FileHash "$entry/bin/Debug/net10.0/wind-assets/$bundleName").Hash -ne [IO.Path]::GetFileNameWithoutExtension($bundleName)) {
    throw 'Damaged bundle reached the application.'
}
$aggregate = "$entry/obj/Debug/net10.0/wind/platform-android/application.report.json"
Copy-Item -LiteralPath $aggregate -Destination "$work/before.json"
$time = (Get-Item "$client/phone.dat").LastWriteTimeUtc
Set-Content "$client/phone.dat" 'mobile2'
[IO.File]::SetLastWriteTimeUtc("$client/phone.dat", $time)
if ((Build-WindProfile) -eq $android -or (Get-Item $other).LastWriteTimeUtc -ne $untouched) {
    throw 'Preserved timestamp missed new content or invalidated the other catalog.'
}
dotnet $pack diff "$work/before.json" $aggregate --report "$work/diff.json"
if ($LASTEXITCODE) { throw 'Application report comparison failed.' }
$diff = Get-Content "$work/diff.json" -Raw | ConvertFrom-Json
if ($diff.resources.Count -ne 1 -or $diff.resources[0].id -ne 'demo:Item' -or
    $diff.resources[0].reasons -notcontains 'content' -or $diff.textureBytes.delta -ne 0 -or $diff.newBundleBytes -le 0) {
    throw 'Failed to isolate a same-size application resource change.'
}
$time = (Get-Item "$entry/wind.profiles.json").LastWriteTimeUtc
Set-Content "$entry/wind.profiles.json" '{"profiles":{"mobile":{},"android":{"inherits":"desktop"},"desktop":{}}}'
[IO.File]::SetLastWriteTimeUtc("$entry/wind.profiles.json", $time)
if ((Build-WindProfile) -ne $desktop) { throw 'Shared profile content change was ignored.' }
# Force a rejection with a configuration-only change. Check both a failed
# incremental retry and recovery after raising the budget.
$manifest = Get-Content "$client/data.json" -Raw | ConvertFrom-Json
foreach ($n in 1..4) {
    $manifest.resources += @{ id="Clone$n"; type="wind.image"; group="ui"; source="star.png" }
}
$manifest | ConvertTo-Json -Depth 8 | Set-Content "$client/data.json"
$good = Build-WindProfile
$limited = Get-Content "$data.report.json" -Raw | ConvertFrom-Json
if ($limited.compilation.memoryWaits -lt 1 -or $limited.compilation.peakReservedBytes -gt 2MB) {
    throw 'The scheduler failed to throttle overlapping decodes.'
}
dotnet build "$entry/Entry.csproj" --no-restore -v:q -p:WindEngineResourceBuildMemoryMiB=1 *> "$work/build-limit.log"
if ($LASTEXITCODE -eq 0 -or !(Select-String -Path "$work/build-limit.log" -SimpleMatch 'WIND003') -or
    (Get-FileHash $data).Hash -ne $good) {
    throw 'Oversized job did not fail before publication.'
}
$publicProfile = [IO.Path]::ChangeExtension($data, '.wprofile')
$profileHash = (Get-FileHash $publicProfile).Hash
foreach ($attempt in 1..2) {
    dotnet build "$entry/Entry.csproj" -v:q -p:NuGetAudit=false -p:WindEngineResourceTextureBudgetMiB=1 *> "$work/budget.log"
    if ($LASTEXITCODE -eq 0 -or !(Select-String -Path "$work/budget.log" -SimpleMatch 'Texture budget exceeded')) {
        throw "Expected texture budget failure on attempt $attempt."
    }
    $failed = Get-Content "$data.report.json" -Raw | ConvertFrom-Json
    if (!$failed.textureMemory.exceeded -or (Get-FileHash $data).Hash -ne $good -or (Get-FileHash $publicProfile).Hash -ne $profileHash) {
        throw "Budget failure lost diagnostics or changed published outputs."
    }
}
if ((Build-WindProfile) -ne $good) { throw 'Failed to recover after a rejected budget.' }
$manifest.PSObject.Properties.Remove("userPacks")
$manifest | ConvertTo-Json -Depth 8 | Set-Content "$client/data.json"
$null = Build-WindProfile
if (Test-Path $publicProfile) { throw 'A stale user pack profile survived a successful rebuild.' }
# Each catalog fits 1 MiB, but their combined texture footprint does not.
$manifest.resources = @($manifest.resources | Select-Object -First 4)
$manifest | ConvertTo-Json -Depth 8 | Set-Content "$client/data.json"
$second = Get-Content "$client/other.json" -Raw | ConvertFrom-Json
$second.resources += @($manifest.resources | Select-Object -Skip 1)
$second | ConvertTo-Json -Depth 8 | Set-Content "$client/other.json"
$null = Build-WindProfile
$app = Get-Content "$entry/obj/Debug/net10.0/wind/platform-android/application.report.json" -Raw | ConvertFrom-Json
if ($app.textureMemory.total.estimatedBytes -ne 1572864 -or $app.packages.demo.count -ne 3 -or $app.packages.other.count -ne 3) {
    throw 'Entry did not collect both referenced resource packages.'
}
dotnet build "$entry/Entry.csproj" --no-restore -v:q -p:WindEngineResourceTextureBudgetMiB=1 *> "$work/aggregate.log"
if ($LASTEXITCODE -eq 0 -or !(Select-String -Path "$work/aggregate.log" -SimpleMatch '[application] Texture budget exceeded')) {
    throw 'Combined texture budget did not reject the build.'
}
$null = Build-WindProfile
dotnet publish "$entry/Entry.csproj" --no-restore -c Debug -v:q -p:WindEnginePublishContentArchive=false -o "$work/out"
if ($LASTEXITCODE) { throw 'Loose publish failed.' }
# Simulate externally supplied content. The project cannot rebuild these files,
# so publishing must reject a corrupted bundle before copying it to the package.
$external = New-Item -ItemType Directory -Path "$work/external"
Set-Content "$work/external.json" '{"package":"third","resources":[{"id":"Test","type":"wind.binary","group":"data","source":"external.bin"}]}'
Set-Content "$work/external.bin" 'from package'
dotnet $pack bundle "$work/external.json" "$external/Third.catalog" --no-cache
if ($LASTEXITCODE) { throw 'Failed to prepare external assets.' }
$damaged = Get-ChildItem -LiteralPath $external -Filter '*.bundle' | Select-Object -First 1
$bytes = [IO.File]::ReadAllBytes($damaged.FullName)
$bytes[-1] = $bytes[-1] -bxor 1
[IO.File]::WriteAllBytes($damaged.FullName, $bytes)
dotnet publish "$entry/Entry.csproj" --no-build -c Debug -v:q -p:WindEnginePublishContentArchive=false -o "$work/rejected" *> "$work/publish.log"
if ($LASTEXITCODE -eq 0 -or !(Select-String -Path "$work/publish.log" -SimpleMatch 'Content checksum mismatch') -or
    (Test-Path "$work/rejected/wind-assets/$($damaged.Name)")) {
    throw 'Loose publish did not stop corrupt external content.'
}
$bytes[-1] = $bytes[-1] -bxor 1
[IO.File]::WriteAllBytes($damaged.FullName, $bytes)
dotnet publish "$entry/Entry.csproj" --no-build -c Debug -v:q -p:WindEnginePublishContentArchive=false -o "$work/rejected"
if ($LASTEXITCODE -or (Get-FileHash "$work/rejected/wind-assets/$($damaged.Name)").Hash -ne $damaged.BaseName) {
    throw 'Loose publish did not recover from repaired content.'
}
# Validate each packaged starter profile against one real image.
$template = "$work/template/wind.profiles.json"
dotnet $pack init-profiles $template
if ($LASTEXITCODE) { throw 'Failed to create the starter profiles.' }
dotnet $pack init-profiles $template *> "$work/duplicate.log"
if (!$LASTEXITCODE -or (Get-FileHash $template).Hash -ne (Get-FileHash "$root/tools/WindEngine.Build/templates/wind.profiles.json").Hash) {
    throw 'Starter profiles changed or were overwritten.'
}
Set-Content "$work/template/art.json" '{"package":"art","resources":[{"id":"Star","type":"wind.image","source":"../client/star.png","group":"sprites","preset":"scenery"}]}'
dotnet $pack validate "$work/template/art.json" --strict --all-profiles --report "$work/template/results.json"
if ($LASTEXITCODE) { throw 'Starter profile validation failed.' }
$results = Get-Content "$work/template/results.json" -Raw | ConvertFrom-Json
$profiles = Get-Content $template -Raw | ConvertFrom-Json
if ($results.Count -ne 1 + @($profiles.profiles.PSObject.Properties).Count) {
    throw 'Missing starter profile results.'
}
Write-Output "PASS resource profiles, selective output repair, publish and application budgets. $work"
