# By default, pack just the weaver and build the runtime projects from source.
# Supply -ToolFeed and -RuntimeFeed to replay with existing packages. Use -NativeAot on Windows x64.
param([string] $OutputDirectory, [string] $ToolFeed, [string] $RuntimeFeed, [switch] $NativeAot)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/external-hook-structures' }
$out = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$version = ([xml](Get-Content "$repo/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
if (!$ToolFeed) {
    $ToolFeed = "$out/feed"
    dotnet pack "$repo/tools/WindEngine.Mod.Build" -c Release --artifacts-path "$out/tool" -o $ToolFeed --nologo -v:q
    if ($LASTEXITCODE) { throw 'Could not pack the weaver.' }
}

# The ordinary feed and global cache can contain an older build with the same ID and version.
$package = "WindEngine.Mod.Build.$version.nupkg"
$hash = (Get-FileHash -LiteralPath "$ToolFeed/$package").Hash
$cache = "$out/packages/$($hash.Substring(0, 12))"
$config = "$out/NuGet.Config"
$runtimeSource = if ($RuntimeFeed) { (Resolve-Path $RuntimeFeed).Path } else { (Resolve-Path $ToolFeed).Path }
$globalPackages = (dotnet nuget locals global-packages --list --force-english-output) -replace '^global-packages: ', ''
@"
<configuration>
  <packageSources>
    <clear />
    <add key="tool" value="$([Security.SecurityElement]::Escape((Resolve-Path $ToolFeed).Path))" />
    <add key="runtime" value="$([Security.SecurityElement]::Escape($runtimeSource))" />
    <add key="cached" value="$([Security.SecurityElement]::Escape($globalPackages))" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="tool"><package pattern="WindEngine.Mod.Build" /></packageSource>
    <packageSource key="runtime"><package pattern="WindEngine*" /></packageSource>
    <packageSource key="cached"><package pattern="*" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
"@ | Set-Content -LiteralPath $config

$project = "$PSScriptRoot/ExternalHookStructures.csproj"
$options = @('-c', 'Release', '--artifacts-path', "$out/build", '--nologo', '-v:q',
    "-p:RestorePackagesPath=$cache", "-p:UseRuntimePackages=$([bool]$RuntimeFeed)")
dotnet build $project @options --configfile $config
if ($LASTEXITCODE) { throw 'Building the external hook host failed.' }
$restored = "$cache/windengine.mod.build/$version"
if ((Get-FileHash "$restored/$($package.ToLowerInvariant())").Hash -cne $hash) { throw 'Wrong weaver package.' }

$player = "$out/build/bin/ExternalHookStructures/release/ExternalHookStructures.dll"
dotnet $player
if ($LASTEXITCODE) { throw 'External hook replay failed.' }

Add-Type -Path "$restored/tools/net10.0/Mono.Cecil.dll"
$module = [Mono.Cecil.ModuleDefinition]::ReadModule($player)
try {
    $move = $module.GetType('Board').Methods | Where-Object Name -EQ Move
    if ($move.FullName -cne 'WindEngine.Rect Board::Move(WindEngine.Rect,WindEngine.Point)' -or
        $move.ReturnType.Scope.Name -cne 'WindEngine' -or $move.Parameters[0].ParameterType.Scope.Name -cne 'WindEngine') {
        throw 'Woven gameplay must use the original types in WindEngine.dll.'
    }
    $codecs = @($module.Types | Where-Object Namespace -EQ 'WindEngine.Mod.Generated')
    if ($codecs.Count -ne 6) { throw 'Expected exactly six external codecs.' }
    foreach ($name in 'WindEngine.Rect','WindEngine.Point','WindEngine.FRect','WindEngine.FPoint','WindEngine.Graphics.Drawing.Color','Geometry.Tile') {
        $pair = @($codecs | Where-Object { $_.Methods[0].Parameters[0].ParameterType.FullName -ceq $name })
        if ($pair.Count -ne 1 -or $pair[0].Methods.Count -ne 2 -or $pair[0].Methods.IsStatic -contains $false -or
            $pair[0].Methods[1].ReturnType.FullName -cne $name) { throw "Expected one static codec pair for $name." }
        $ctor = $pair[0].Methods[1].Body.Instructions | Where-Object { $_.OpCode.Name -eq 'newobj' }
        if ($ctor.Operand.DeclaringType.FullName -cne $name -or
            ($name -eq 'WindEngine.Graphics.Drawing.Color' -and $ctor.Operand.Parameters.Count -ne 4)) {
            throw "Wrong reconstruction constructor for $name."
        }
    }
} finally { $module.Dispose() }
Write-Output 'Verified external signature, codec reuse, public construction and four-channel Color.'

$rejections = @{
    WRONG_NAME = 'Geometry.WrongName.*no matching public constructor.*Width.*value'
    WRONG_TYPE = 'Geometry.WrongType.*no matching public constructor.*Int32 Width.*Int64 width'
    AMBIGUOUS = 'Geometry.Ambiguous.*ambiguous public constructors.*Width'
    COLLISION = 'Geometry.Collision.*ambiguous members.*X'
    REFERENCE = 'Geometry.Reference.*Label.*scalar'
    HIDDEN = 'Geometry.Hidden.*getter.*secret'
    NONPUBLIC = 'Geometry.NonPublic.*no matching public constructor.*Width'
    NESTED = 'Geometry.Nested.*Tile.*scalar'
    ENUM = 'Geometry.Axis.*enum'
    INLINE_ARRAY = 'Geometry.Coordinates.*inline arrays'
    REF_STRUCT = 'Geometry.Borrowed.*ref structs'
    OVERLAP = 'Geometry.Overlap.*sequential'
    BYREF = 'Unsupported \[ModHook\] signature.*WindEngine.Rect&'
    ASYNC = '\[ModResultHook\].*scalar.*WindEngine.Rect'
    EXPORT = 'Unsupported \[ModExport\] signature.*WindEngine.Rect'
}
foreach ($case in $rejections.Keys) {
    $log = dotnet build $project @options --no-restore --no-dependencies "-p:RejectCase=$case" 2>&1 | Out-String
    if (!$LASTEXITCODE -or $log -notmatch $rejections[$case]) { throw "Unexpected result for $case. $log" }
}
Write-Output "Verified $($rejections.Count) rejected signatures and diagnostics."

if ($NativeAot) {
    dotnet publish $project @options --configfile $config -r win-x64 -p:PublishHostAot=true -o "$out/native"
    if ($LASTEXITCODE) { throw 'NativeAOT publish failed.' }
    & "$out/native/ExternalHookStructures.exe"
    if ($LASTEXITCODE) { throw 'NativeAOT replay failed.' }
}
