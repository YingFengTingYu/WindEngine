param([string]$Version)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
if (!$Version) {
    $Version = ([xml](Get-Content (Join-Path $repoRoot 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
}
$consumer = Join-Path $repoRoot 'artifacts/package-consumer'
$feed = Join-Path $repoRoot 'artifacts/packages'
New-Item -ItemType Directory -Path $consumer -Force | Out-Null
# Stop MSBuild directory searches at this directory: the consumer must supply all its own settings.
Set-Content (Join-Path $consumer 'Directory.Build.props') '<Project />' -Encoding utf8NoBOM
Set-Content (Join-Path $consumer 'Directory.Build.targets') '<Project />' -Encoding utf8NoBOM
$project = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
  <ItemGroup>
    <PackageReference Include="WindEngine.Spine" Version="$Version" />
    <PackageReference Include="WindEngine.Testing" Version="$Version" />
  </ItemGroup>
</Project>
"@
Set-Content (Join-Path $consumer 'Consumer.csproj') $project -Encoding utf8NoBOM
Set-Content (Join-Path $consumer 'character.json') '{"skeleton":"Skeleton","atlas":"Atlas","images":{"page.png":"Page"}}' -Encoding utf8NoBOM
Set-Content (Join-Path $consumer 'skeleton.json') '{"bones":[{"name":"root"}],"animations":{"idle":{}}}' -Encoding utf8NoBOM
Set-Content (Join-Path $consumer 'character.atlas') @'
page.png
size: 1,1
filter: Nearest,Nearest
pma: true
pixel
bounds: 0,0,1,1
'@ -Encoding utf8NoBOM
# One opaque white pixel.
$pixel = [Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4////fwAJ+wP9KobjigAAAABJRU5ErkJggg==')
[System.IO.File]::WriteAllBytes((Join-Path $consumer 'page.png'), $pixel)
$manifest = @'
{
    "package": "demo",
    "namespace": "Demo.namespace",
    "class": "event",
    "resources": [
        {"id":"resources","group":"GLOBAL","type":"wind.spine","source":"character.json"},
        {"id":"Skeleton","group":"GLOBAL","type":"wind.binary","source":"skeleton.json"},
        {"id":"Atlas","group":"GLOBAL","type":"wind.binary","source":"character.atlas"},
        {"id":"Page","group":"GLOBAL","type":"wind.image","source":"page.png"}
    ]
}
'@
Set-Content (Join-Path $consumer 'pack.json') $manifest -Encoding utf8NoBOM
$tool = Join-Path $repoRoot 'tools/WindEngine.Pack/bin/Release/net10.0/WindEngine.Pack.dll'
$plugin = Join-Path $repoRoot 'tools/WindEngine.Spine.Build/bin/Release/net10.0/WindEngine.Spine.Build.dll'
dotnet $tool bundle (Join-Path $consumer 'pack.json') (Join-Path $consumer 'demo.catalog') --plugin $plugin --code (Join-Path $consumer 'Resources.g.cs')
if ($LASTEXITCODE -ne 0) {
    throw 'Dynamic packer plugin failed.'
}
$program = @'
using WindEngine;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Resources;
using RenderContext render = new(new HeadlessGraphicsDriver(new HeadlessHost()));
using ResourceManager resources = new();
resources.Register(new BinaryResourceLoader());
resources.Register(new ImageResourceLoader(render));
resources.Register(new SpineResourceLoader());
resources.MountAssetCatalog("demo", Path.GetFileName(args[0]), new WindEngine.Assets.LooseAssetStorage(Path.GetDirectoryName(args[0])!));
Demo.@namespace.@event generated = new(resources);
using (ResourceLease<SpineAsset> lease = generated.resources.Load())
{
    SpineAsset asset = lease.Value;
    if (asset.SkeletonData.FindAnimation("idle") == null ||
        asset.Atlas.FindRegion("pixel")?.page.rendererObject is not Image)
    {
        throw new InvalidOperationException("The Spine animation or atlas texture did not load.");
    }
}
resources.Unmount("demo");

sealed class HeadlessHost : IGraphicsDriverHost
{
    public nint WindowHandle => 0;
    public int BackBufferWidth => 1;
    public int BackBufferHeight => 1;
    public int DisplayWidth => 1;
    public int DisplayHeight => 1;
    public bool IsFullScreen => false;
    public bool IsRenderThread => true;
    public void InvokeOnRenderThread(Action action) => action();
    public T InvokeOnRenderThread<T>(Func<T> action) => action();
    public void SetPreferredWindowSize(int width, int height) { }
    public void SetFullScreen(bool fullScreen) { }
    public void ToggleFullScreen() { }
}
'@
Set-Content (Join-Path $consumer 'Program.cs') $program -Encoding utf8NoBOM
dotnet restore (Join-Path $consumer 'Consumer.csproj') --source $feed -p:NuGetAudit=false -v:q
if ($LASTEXITCODE -ne 0) {
    throw 'Consumer restore failed.'
}
dotnet run --project (Join-Path $consumer 'Consumer.csproj') --no-restore -- (Join-Path $consumer 'demo.catalog')
if ($LASTEXITCODE -ne 0) {
    throw 'Consumer execution failed.'
}
$assets = Get-Content (Join-Path $consumer 'obj/project.assets.json') -Raw | ConvertFrom-Json
foreach ($library in $assets.libraries.PSObject.Properties) {
    if ($library.Value.type -ne 'package') {
        throw "Unexpected source dependency: $($library.Name)"
    }
}
Write-Output 'PASS: NuGet-only consumer, dynamic Spine plugin, generated API, catalog and bundle loader.'
