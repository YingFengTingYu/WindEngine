param(
    [string]$Version,
    [string]$Feed = "$PSScriptRoot/../artifacts/packages",
    [string]$Work = "$PSScriptRoot/../artifacts"
)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
if (!$Version) {
    $Version = ([xml](Get-Content (Join-Path $repoRoot 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
}
$registered = (Get-Content (Join-Path $PSScriptRoot 'platforms.json') -Raw | ConvertFrom-Json).platforms.id
$platforms = Get-ChildItem (Join-Path $repoRoot 'src/platforms') -Directory -Filter 'WindEngine.Platforms.*' |
    ForEach-Object { $_.Name.Substring('WindEngine.Platforms.'.Length).ToLowerInvariant().Replace('.', '-') }
$drift = Compare-Object $platforms $registered -CaseSensitive
if ($drift) { throw "Update build/platforms.json to match src/platforms: $($drift.InputObject -join ', ')" }
$feed = (Resolve-Path -LiteralPath $Feed).Path
$consumer = Join-Path $Work 'nuget-consumer'
$inputs = Join-Path $consumer 'assets'
New-Item -ItemType Directory -Path $inputs -Force | Out-Null
# Stop MSBuild directory searches at this directory: the consumer must supply all its own settings.
Set-Content (Join-Path $consumer 'Directory.Build.props') '<Project />' -Encoding utf8NoBOM
Set-Content (Join-Path $consumer 'Directory.Build.targets') '<Project />' -Encoding utf8NoBOM
# Verify that NuGet selects the matching assemblies and deploys both asset catalogs.
$multiTargetPackages = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'multi-target-packages.txt')
$portablePlatformPackages = @(Get-Content -LiteralPath (Join-Path $PSScriptRoot 'portable-platform-packages.txt') |
    Where-Object { Test-Path -LiteralPath (Join-Path $feed "$_.$Version.nupkg") })
$classicMonoPlatformPackages = @(Get-Content -LiteralPath (Join-Path $PSScriptRoot 'classic-mono-platform-packages.txt') |
    Where-Object { Test-Path -LiteralPath (Join-Path $feed "$_.$Version.nupkg") })
$corePackages = @($multiTargetPackages) + $portablePlatformPackages + $classicMonoPlatformPackages
$core = Join-Path $Work 'nuget-core-consumer'
New-Item -ItemType Directory -Path $core -Force | Out-Null
Set-Content (Join-Path $core 'Directory.Build.props') '<Project />' -Encoding utf8NoBOM
Set-Content (Join-Path $core 'Directory.Build.targets') '<Project />' -Encoding utf8NoBOM
Set-Content (Join-Path $core 'Core.csproj') @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFrameworks>netstandard2.1;net8.0;net10.0</TargetFrameworks><DefaultItemExcludes>host/**;obj/**;bin/**</DefaultItemExcludes></PropertyGroup>
  <ItemGroup><PackageReference Include="$($corePackages -join ';')" Version="$Version" /></ItemGroup>
</Project>
"@ -Encoding utf8NoBOM
Set-Content (Join-Path $core 'Drawing.cs') @'
using System;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Geometry;
using WindEngine.Graphics.Imaging;

public static class Drawing
{
    public static void Draw(DrawingContext context, MemoryImage image, PixelEditor edit)
    {
        image.EditPixels(edit);
        Span<TriangleVertices> batch = stackalloc TriangleVertices[1];
        batch[0][0] = new TriVertex(0, 0);
        batch[0][1] = new TriVertex(1, 0);
        batch[0][2] = new TriVertex(0, 1);
        context.DrawTrianglesTex(image, batch, batch.Length);
    }
}
'@ -Encoding utf8NoBOM
Copy-Item -LiteralPath (Join-Path $repoRoot 'tests/PackageContracts/Portable.cs') -Destination $core -Force
# A custom feed must apply to every restore, including nested runtime hosts.
foreach ($project in $core, $consumer) {
    [xml]$config = Get-Content -LiteralPath (Join-Path $repoRoot 'NuGet.Config') -Raw
    ($config.configuration.packageSources.add | Where-Object key -eq 'WindEngine local').value = $feed
    ($config.configuration.packageSourceMapping.packageSource | Where-Object key -eq 'WindEngine local').package.pattern = 'WindEngine*'
    $config.Save((Join-Path $project 'NuGet.Config'))
}
dotnet build (Join-Path $core 'Core.csproj') -p:NuGetAudit=false -v:q
if ($LASTEXITCODE -ne 0) { throw 'Core package build failed.' }
& "$PSScriptRoot/verify-resolved-packages.ps1" -Assets "$core/obj/project.assets.json"
$targets = (Get-Content (Join-Path $core 'obj/project.assets.json') -Raw | ConvertFrom-Json -AsHashtable).targets
foreach ($framework in 'netstandard2.1', 'net8.0', 'net10.0') {
    foreach ($package in $corePackages) {
        $library = $targets[$framework]["$package/$Version"]
        $assetFramework = $framework
        if ($package -in $classicMonoPlatformPackages -or ($framework -eq 'net8.0' -and $package -in $portablePlatformPackages)) {
            $assetFramework = 'netstandard2.1'
        }
        $assembly = "lib/$assetFramework/$package.dll"
        if (!$library -or !$library.compile.Contains($assembly) -or !$library.runtime.Contains($assembly)) {
            throw "$package did not resolve $assembly for compilation and execution."
        }
    }
    foreach ($catalog in 'engine.catalog', 'spine.catalog') {
        if (!(Test-Path -LiteralPath (Join-Path $core "bin/Debug/$framework/wind-assets/$catalog"))) {
            throw "Missing $catalog for $framework."
        }
    }
}

# Run exactly the same portable caller against each modern runtime asset.
$cross = Join-Path $core 'host'
New-Item -ItemType Directory -Path $cross -Force | Out-Null
Set-Content (Join-Path $cross 'Host.csproj') @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFrameworks>net8.0;net10.0</TargetFrameworks><OutputType>Exe</OutputType></PropertyGroup>
  <ItemGroup>
    <PackageReference Include="WindEngine" Version="[$Version]" />
    <Reference Include="Core" HintPath="../bin/Debug/netstandard2.1/Core.dll" />
  </ItemGroup>
</Project>
"@ -Encoding utf8NoBOM
Copy-Item -LiteralPath (Join-Path $repoRoot 'tests/PackageContracts/Archive.cs') -Destination $cross -Force
Set-Content (Join-Path $cross 'Program.cs') 'Portable.Check(); await Archive.Check(args[0]);' -Encoding utf8NoBOM
foreach ($runtime in 'net8.0', 'net10.0') {
    dotnet run --project (Join-Path $cross 'Host.csproj') -f $runtime -p:NuGetAudit=false -- (Join-Path $repoRoot 'tests/PackageContracts/fixtures')
    if ($LASTEXITCODE -ne 0) { throw "Portable API contract failed on $runtime." }
}

$project = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
    <WindEngineAppPlatform>freebsd</WindEngineAppPlatform>
    <ApplicationTitle>Wind &amp; Engine = 示例</ApplicationTitle>
    <ApplicationId>org.example.consumer</ApplicationId>
    <ApplicationDisplayVersion>2.3.4</ApplicationDisplayVersion>
    <WindEngineGenerateAppInfo>true</WindEngineGenerateAppInfo>
    <WindEngineAppIconSource>$repoRoot/samples/artwork/Hello.png</WindEngineAppIconSource>
  </PropertyGroup>
  <ItemGroup>
    <WindEngineAppTitle Include="zh" Text="简体 &amp; 中文" />
    <WindEngineAppTitle Include="zh-Hant" Text="繁體中文" />
    <PackageReference Include="WindEngine.Animation.Spine" Version="$Version" />
    <PackageReference Include="WindEngine.Build" Version="$Version" PrivateAssets="all" />
    <PackageReference Include="WindEngine.Animation.Spine.Build" Version="$Version"
                      PrivateAssets="all" ExcludeAssets="all" GeneratePathProperty="true" />
    <WindResourcePlugin Include="`$(PkgWindEngine_Animation_Spine_Build)/lib/net10.0/WindEngine.Animation.Spine.Build.dll" />
    <PackageReference Include="WindEngine.Particles.Cocos" Version="$Version" GeneratePathProperty="true" />
    <PackageReference Include="WindEngine.Particles.Cocos.Build" Version="$Version"
                      PrivateAssets="all" ExcludeAssets="all" GeneratePathProperty="true" />
    <WindResource Include="assets/pack.json" LogicalName="demo.catalog" />
    <PackageReference Include="WindEngine.Audio.Interactive" Version="$Version" />
    <PackageReference Include="WindEngine.Audio.Interactive.Build" Version="$Version" PrivateAssets="all" />
    <PackageReference Include="WindEngine.Audio.Tracker" Version="$Version" />
    <PackageReference Include="WindEngine.Testing" Version="$Version" />
  </ItemGroup>
  <Target Name="StageParticleCompiler" BeforeTargets="WindEnginePrepareResources">
    <ItemGroup>
      <_ParticleCompiler Include="`$(PkgWindEngine_Particles_Cocos_Build)/lib/net10.0/WindEngine.Particles.Cocos.Build.dll" />
      <_ParticleCompiler Include="`$(PkgWindEngine_Particles_Cocos)/lib/net10.0/WindEngine.Particles.Cocos.dll" />
      <WindResourcePlugin Include="`$(IntermediateOutputPath)particles-cocos/WindEngine.Particles.Cocos.Build.dll" />
    </ItemGroup>
    <Copy SourceFiles="@(_ParticleCompiler)" DestinationFolder="`$(IntermediateOutputPath)particles-cocos" SkipUnchangedFiles="true" />
  </Target>
</Project>
"@
Set-Content (Join-Path $consumer 'Consumer.csproj') $project -Encoding utf8NoBOM
Set-Content (Join-Path $inputs 'bank.json') '{"events":{"UI.Click":{"play":{"sound":"Click"}}},"parameters":{"Speed":0},"tracks":{"Menu":"Theme"}}' -Encoding utf8NoBOM
Set-Content (Join-Path $inputs 'character.json') '{"skeleton":"Skeleton","atlas":"Atlas","images":{"page.png":"Page"}}' -Encoding utf8NoBOM
Set-Content (Join-Path $inputs 'skeleton.json') '{"bones":[{"name":"root"}],"animations":{"idle":{}}}' -Encoding utf8NoBOM
Set-Content (Join-Path $inputs 'turn.json') '{"skeleton":"Binary","format":"binary","atlas":"Atlas","images":{"page.png":"Page"}}' -Encoding utf8NoBOM
# Spine 4.3, one root bone rotating from 0 to 90 degrees in one second.
$skeleton = [Convert]::FromHexString(
    '000000000000000006342E332E30' + '0000000000000000000000000000000042C80000' +
    '00000105726F6F74' + '0000000000000000000000003F8000003F8000000000000000000000' +
    '000000000000' + '0000000000' + '01057475726E' + '0100010001000200' +
    '00000000000000003F80000042B4000000' + '000000000000000000')
[IO.File]::WriteAllBytes((Join-Path $inputs 'turn.skel'), $skeleton)
Set-Content (Join-Path $inputs 'character.atlas') @'
page.png
size: 1,1
filter: Nearest,Nearest
pma: true
pixel
bounds: 0,0,1,1
'@ -Encoding utf8NoBOM
# One opaque white pixel.
$pixel = [Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4////fwAJ+wP9KobjigAAAABJRU5ErkJggg==')
[System.IO.File]::WriteAllBytes((Join-Path $inputs 'page.png'), $pixel)
Set-Content (Join-Path $inputs 'spark.plist') @'
<plist version="1.0"><dict>
  <key>maxParticles</key><integer>8</integer>
  <key>particleLifespan</key><real>1</real>
  <key>duration</key><real>-1</real>
  <key>blendFuncSource</key><integer>770</integer>
  <key>blendFuncDestination</key><integer>1</integer>
</dict></plist>
'@ -Encoding utf8NoBOM
Copy-Item (Join-Path $repoRoot 'tests/WindEngine.Tests/Fixtures/audio/ms-adpcm-sine.wav') $inputs -Force
Copy-Item (Join-Path $repoRoot 'tests/WindEngine.Tests/Fixtures/tracker/basic.xm') $inputs -Force
$manifest = @'
{
    "package": "demo",
    "namespace": "Demo.namespace",
    "class": "event",
    "resources": [
        {"id":"resources","group":"GLOBAL","type":"wind.spine","source":"character.json"},
        {"id":"Skeleton","group":"GLOBAL","type":"wind.binary","source":"skeleton.json"},
        {"id":"Turn","group":"GLOBAL","type":"wind.spine","source":"turn.json"},
        {"id":"Binary","group":"GLOBAL","type":"wind.binary","source":"turn.skel"},
        {"id":"Atlas","group":"GLOBAL","type":"wind.binary","source":"character.atlas"},
        {"id":"Click","group":"GLOBAL","type":"wind.sound","source":"ms-adpcm-sine.wav"},
        {"id":"SoundBank","group":"GLOBAL","type":"wind.audioBank","source":"bank.json"},
        {"id":"Theme","group":"GLOBAL","type":"wind.music","source":"basic.xm"},
        {"id":"Spark","group":"GLOBAL","type":"wind.cocos-particle","source":"spark.plist","properties":{"texture":"Page"}},
        {"id":"Page","group":"GLOBAL","type":"wind.image","source":"page.png"}
    ]
}
'@
Set-Content (Join-Path $inputs 'pack.json') $manifest -Encoding utf8NoBOM
$program = @'
using WindEngine.Animation.Spine;
using WindEngine.Particles.Cocos;
using WindEngine.Input;
using WindEngine;
using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Graphics.Drawing;
using WindEngine.Audio;
using WindEngine.Audio.Devices;
using WindEngine.Audio.Decoding;
using WindEngine.Audio.Playback;
using WindEngine.Audio.Tracker;
using WindEngine.Audio.Interactive;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Resources;
using WindEngine.Resources.Loaders;
using WindEngine.Text.HitTesting;
using WindEngine.Text.Vertical;
using WindEngine.Generated;
if (AppInfo.GetTitle("zh-CN") != "简体 & 中文" || AppInfo.GetTitle("zh-Hant-TW") != "繁體中文" ||
    AppInfo.Title != AppInfo.GetTitle(System.Globalization.CultureInfo.CurrentUICulture.Name) ||
    AppInfo.GetTitle("fr") != "Wind & Engine = 示例" || AppInfo.Id != "org.example.consumer" || AppInfo.DisplayVersion != "2.3.4")
    throw new InvalidOperationException("Incorrect application metadata.");
using var icon = typeof(Program).Assembly.GetManifestResourceStream("WindEngine.AppIcon.png");
if (icon == null || icon.ReadByte() != 0x89) throw new InvalidOperationException("Missing application icon.");
var host = new HeadlessHost();
using (var game = AppHostServices.Create(services => new Game(services),
    new(new HeadlessGraphicsDriver(host), host, host, _ => { })))
{
    game.Resize(1, 1, 1, 1);
    game.Initialize();
    using var languages = game.Resources.Get<BinaryResource>(new ResourceId("engine", "OpenTypeLanguages")).Load();
    if (languages.Value.Bytes.IsEmpty || typeof(ResourceManager).Assembly.GetManifestResourceNames().Any(n => n.Contains("OpenTypeLanguages")))
        throw new InvalidOperationException("The packaged OpenType registry must come from the font bundle.");
    using var font = game.Fonts.Create(18, culture: "zh-Hant-HK");
    VerticalTextLayout columns = font.LayoutVerticalText("香港", order: VerticalColumnOrder.LeftToRight);
    TextCaret caret = columns.HitTestCaret(0, 0);
    if (caret.Offset != 0 || columns.Height <= 0) throw new InvalidOperationException("Packaged vertical text failed.");
    if (!game.Tick(game.Frames.Step) || !game.ExitRequested || Application.Current != null)
        throw new InvalidOperationException("Application lifecycle probe failed.");
}
using RenderContext render = new(new HeadlessGraphicsDriver(new HeadlessHost()));
using ResourceManager resources = new();
var device = new Probe();
var decoders = MusicDecoderRegistry.CreateDefault();
TrackerMusicDecoder.RegisterAll(decoders);
using var audio = new AudioService(device, decoders);
resources.Register(new SoundResourceLoader(audio));
resources.Register(new AudioBankLoader());
resources.Register(new MusicResourceLoader(audio));
resources.Register(new BinaryResourceLoader());
resources.Register(new ImageResourceLoader(render));
resources.Register(new RenderEffectResourceLoader());
SpineModule.Register(resources);
CocosParticleModule.Register(resources);
using var shader = new SpineResources(resources).TwoColor.Load();
resources.MountAssetCatalog("demo", "demo.catalog");
Demo.@namespace.@event generated = new(resources);
using (var events = audio.LoadBank(generated.SoundBank))
{
    if (!events.SetParameter(Demo.@namespace.@event.SoundBankParameters.Speed, 1) ||
        events.Post(Demo.@namespace.@event.SoundBankEvents.UI_Click) == null)
        throw new InvalidOperationException("Missing compiled interactive audio IDs.");
    if (!events.PlayMusic("Menu") || events.CurrentTrack?.TrackerPosition == null)
        throw new InvalidOperationException("Missing interactive tracker track.");
}
using (ResourceLease<ParticleAsset> spark = generated.Spark.Load())
using (ResourceLease<Image> page = generated.Page.Load())
{
    var particles = spark.Value.CreateSystem(seed: 7);
    particles.Update(0.2f);
    if (particles.Count != 1 || !ReferenceEquals(spark.Value.Texture, page.Value))
        throw new InvalidOperationException("The generated particle asset or its texture dependency failed.");
}
using (ResourceLease<SpineAsset> lease = generated.resources.Load())
{
    SpineAsset asset = lease.Value;
    var player = asset.CreateAnimation();
    player.SetAnimation("idle", true);
    player.Update(1f / 60);
    if (asset.SkeletonData.FindAnimation("idle") == null ||
        asset.Atlas.FindRegion("pixel")?.page.rendererObject is not Image)
    {
        throw new InvalidOperationException("The Spine animation or atlas texture did not load.");
    }
}
using (ResourceLease<SpineAsset> lease = generated.Turn.Load())
{
    var player = lease.Value.CreateAnimation();
    global::Spine.Animation turn = player.SetAnimation("turn", false).Animation;
    player.Update(0.5f);
    if (turn.Duration != 1 || Math.Abs(player.Skeleton.RootBone.Pose.Rotation - 45) > 0.001f)
        throw new InvalidOperationException("The binary Spine timeline did not advance.");
}
using (ResourceLease<SoundClip> clip = generated.Click.Load())
using (ResourceLease<MusicTrack> track = generated.Theme.Load())
{
    using var voice = clip.Value.CreateReusableInstance();
    track.Value.Play();
    if (!voice.Play(false) || track.Value.TrackerPosition == null || device.Sources.Count != 2)
        throw new InvalidOperationException("Generated audio handles did not start.");
    audio.Update();
    foreach (var source in device.Sources)
    {
        var pcm = new float[16384];
        source.MixInto(pcm, pcm.Length / 2);
        if (!pcm.Any(value => Math.Abs(value) > .0001f)) throw new InvalidOperationException("Silent decoded audio.");
    }
}
if (device.Sources.Count != 0) throw new InvalidOperationException("Audio source leak.");
resources.Unmount("demo");

sealed class Probe : IAudioDevice
{
    public HashSet<IPcmSource> Sources { get; } = [];
    public AudioFormat MixFormat => new(48000, 2);
    public void RegisterSource(IPcmSource source, AudioBus bus) => Sources.Add(source);
    public void UnregisterSource(IPcmSource source, AudioBus bus) => Sources.Remove(source);
    public void WithAudioLock(AudioBus bus, Action action) => action();
    public bool TryWithAudioLock(AudioBus bus, Action action) { action(); return true; }
    public void DiscardBufferedAudio(AudioBus bus) { }
    public void PumpAudio() { }
}

sealed class Game(AppHostServices services) : Application(services)
{
    protected override void OnDraw(DrawingContext graphics, double interpolation)
    {
        if (Current != this) throw new InvalidOperationException("Application scope missing.");
        RequestExit();
    }
}

sealed class HeadlessHost : IGraphicsDriverHost, IInputSource, IRegistry
{
    public int? MaximumTouchCount => 0;
    public InputKeyboardState GetKeyboardState() => InputKeyboardState.Empty;
    public InputMouseState GetMouseState() => default;
    public IReadOnlyList<InputTouch> GetTouchState() => [];
    public void SetBool(string key, bool value) { }
    public bool? GetBool(string key) => null;
    public void SetInt(string key, int value) { }
    public int? GetInt(string key) => null;
    private readonly Dictionary<string, string> strings = new(StringComparer.Ordinal);
    public void SetString(string key, string value) => strings[key] = value;
    public string GetString(string key) => strings.GetValueOrDefault(key);
    public void SetDouble(string key, double value) { }
    public double? GetDouble(string key) => null;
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
dotnet restore (Join-Path $consumer 'Consumer.csproj') -p:NuGetAudit=false -v:q
if ($LASTEXITCODE -ne 0) {
    throw 'Consumer restore failed.'
}
& "$PSScriptRoot/verify-resolved-packages.ps1" -Assets "$consumer/obj/project.assets.json"
dotnet run --project (Join-Path $consumer 'Consumer.csproj') --no-restore
if ($LASTEXITCODE -ne 0) {
    throw 'Consumer execution failed.'
}
$assets = Get-Content (Join-Path $consumer 'obj/project.assets.json') -Raw | ConvertFrom-Json
foreach ($library in $assets.libraries.PSObject.Properties) {
    if ($library.Value.type -ne 'package') {
        throw "Unexpected source dependency: $($library.Name)"
    }
}
Write-Output 'PASS: NuGet-only consumer, application metadata and icon, application lifecycle, dynamic Spine and Cocos plugins, JSON and binary animations, particle texture and emission, interactive audio bank, generated sound and tracker API, catalog and bundle loader.'
