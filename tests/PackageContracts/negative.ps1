#requires -Version 7.2
param([Parameter(Mandatory)][string]$Work)
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$probe = Join-Path $Work ('contract-probe-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $probe | Out-Null
Set-Content "$probe/Directory.Build.props" '<Project />'
Set-Content "$probe/Directory.Build.targets" '<Project />'
Set-Content "$probe/Probe.csproj" @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>net8.0;net10.0</TargetFrameworks>
    <PackageId>WindEngine.Probe</PackageId>
  </PropertyGroup>
</Project>
'@
Set-Content "$probe/Probe.cs" @'
public abstract class Probe
{
#if NEXT && NET10_0
    protected Probe(string key) { }
    public abstract void Open(int index = 2);
    public abstract void Added();
    public const int Default = 2;
    public enum Kind { Item = 2 }
#else
    protected Probe() { }
    public abstract void Open(int id = 1);
    public const int Default = 1;
    public enum Kind { Item = 1 }
#endif
}
'@
$tool = "$repo/tools/PackageContracts"
foreach ($version in 'FIRST', 'NEXT') {
    dotnet pack "$probe/Probe.csproj" -o "$probe/$version" "-p:DefineConstants=$version" -p:NuGetAudit=false -v:q
    if ($LASTEXITCODE) { throw 'Failed to pack API probe.' }
}
dotnet run --project $tool -c Release --no-build -- snapshot "$probe/FIRST" "$probe/baseline"
if ($LASTEXITCODE) { throw 'Failed to snapshot API probe.' }
# Expect a nonzero exit with each diagnostic, not an unrelated tool failure.
$PSNativeCommandUseErrorActionPreference = $false
$diagnostics = dotnet run --project $tool -c Release --no-build -- verify "$probe/NEXT" "$probe/baseline" 2>&1 | Out-String
if ($LASTEXITCODE -ne 1) { throw "Expected API probe failure. $diagnostics" }
foreach ($change in '[lib/net10.0]', '.ctor(System.String key)', 'Open(optional System.Int32 index = 2)', 'Added()', 'Default = 2', 'Item = 2') {
    if (!$diagnostics.Contains($change)) { throw "Missing $change from API diff. $diagnostics" }
}

dotnet run --project $tool -c Release --no-build -- verify "$probe/FIRST" "$probe/baseline"
if ($LASTEXITCODE) { throw 'Unchanged API probe was rejected.' }

# A package can have an unchanged public API and still accidentally include game assets.
$audioId = 'WindEngine.Audio.Interactive.Build'
$audioDir = New-Item -ItemType Directory -Path "$probe/audio"
$zip = [IO.Compression.ZipFile]::Open("$audioDir/$audioId.1.0.0.nupkg", [IO.Compression.ZipArchiveMode]::Create)
try {
    $writer = [IO.StreamWriter]::new($zip.CreateEntry("$audioId.nuspec").Open())
    try { $writer.Write("<package><metadata><id>$audioId</id></metadata></package>") } finally { $writer.Dispose() }
    $null = $zip.CreateEntry('tools/net10.0/media/test.wav')
} finally { $zip.Dispose() }
$diagnostics = dotnet run --project $tool -c Release --no-build -- verify "$audioDir" "$probe/baseline" --subset 2>&1 | Out-String
if (!$LASTEXITCODE -or !$diagnostics.Contains("Unexpected audio package file in ${audioId}: tools/net10.0/media/test.wav")) {
    throw "Expected the audio package to reject a media file. $diagnostics"
}

# Different TFMs and unrelated packages can resolve independent versions.
$assets = Join-Path $probe 'project.assets.json'
$verify = "$repo/build/verify-resolved-packages.ps1"
$package = @{type='package'}
$graph = @{targets=@{
    'net8.0'=@{'WindEngine/1.0.0'=$package; 'WindEngine.Audio.Tracker/1.0.0'=$package}
    'net10.0'=@{'WindEngine/2.0.0'=$package; 'WindEngine.Animation.Spine/1.0.0'=$package}
}}
$graph | ConvertTo-Json -Depth 6 | Set-Content $assets
& $verify -Assets $assets
$graph.targets['net10.0']['WindEngine.Graphics.OpenGL/1.0.0'] = $package
$graph | ConvertTo-Json -Depth 6 | Set-Content $assets
try {
    & $verify -Assets $assets
    throw 'A mixed driver and core were accepted.'
} catch {
    if ($_.Exception.Message -notlike 'Mixed WindEngine versions on net10.0:*') { throw }
}
# Exercise the consumer target even when NuGet's NU1608 warning is suppressed.
Copy-Item "$repo/build/FriendVersions.targets", "$repo/tests/PackageContracts/api/friends.tsv" -Destination $probe
Set-Content "$probe/Versions.proj" @'
<Project>
  <Import Project="FriendVersions.targets" />
  <Target Name="ResolvePackageAssets">
    <ItemGroup>
      <ResolvedCompileFileDefinitions Include="owner.dll" NuGetPackageId="$(Owner)" NuGetPackageVersion="2.0.0" />
      <ResolvedCompileFileDefinitions Include="friend.dll" NuGetPackageId="$(Friend)" NuGetPackageVersion="$(Selected)" />
    </ItemGroup>
  </Target>
</Project>
'@
foreach ($pair in @(
    @{Owner='WindEngine'; Friend='WindEngine.Graphics.OpenGL'}
    @{Owner='WindEngine.Mod'; Friend='WindEngine.Mod.Lua'}
)) {
    $arguments = @("$probe/Versions.proj", '-t:ResolvePackageAssets', '-v:q', "-p:Owner=$($pair.Owner)", "-p:Friend=$($pair.Friend)")
    dotnet msbuild @arguments -p:Selected=2.0.0
    if ($LASTEXITCODE) { throw "Equal versions rejected for $($pair.Friend)." }
    $diagnostics = dotnet msbuild @arguments -p:Selected=1.0.0 2>&1 | Out-String
    if (!$LASTEXITCODE -or !$diagnostics.Contains("WIND001: $($pair.Friend) 1.0.0")) {
        throw "Expected a specific friend version error. $diagnostics"
    }
}
dotnet msbuild "$probe/Versions.proj" -t:ResolvePackageAssets -v:q -p:Owner=WindEngine -p:Friend=WindEngine.Animation.Spine -p:Selected=1.0.0
if ($LASTEXITCODE) { throw 'Unrelated versions were rejected.' }
Write-Output 'PASS deliberate API and restored version mismatches were rejected.'
