param([string]$OutputDirectory, [string]$X86Dotnet)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-linked-gameplay' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdk = Join-Path $out 'sdk'
if ($X86Dotnet) { $X86Dotnet = (Resolve-Path -LiteralPath $X86Dotnet).Path }

$version = (dotnet --version).Trim()
$sdkRow = dotnet --list-sdks | Where-Object { $_.StartsWith("$version [") } | Select-Object -First 1
if ($sdkRow -notmatch '\[(.+)\]$') { throw "Could not locate .NET SDK $version." }
$csc = Join-Path $Matches[1] "$version/Roslyn/bincore/csc.dll"
$referencePacks = Join-Path (Split-Path $Matches[1] -Parent) 'packs/Microsoft.NETCore.App.Ref'
$source = Join-Path $PSScriptRoot 'Guest'

dotnet build (Join-Path $PSScriptRoot 'LinkedModGameplay.csproj') --artifacts-path $sdk -c Release -m:1 --nologo -v:q
if ($LASTEXITCODE) { throw 'Could not build the game host.' }
$x86Player = Join-Path $sdk 'bin/LinkedModGameplay/release_net10.0/LinkedModGameplay.dll'

function Compile($options) {
    # WindEngine.Mod targets net10.0 and is also used by the net11.0 guest.
    dotnet $csc /nologo /noconfig /nostdlib /optimize+ /deterministic+ /nowarn:1701 "/reference:$runtime" @options
    if ($LASTEXITCODE) { throw "Could not build $($options[-1])." }
}

foreach ($framework in 'net10.0', 'net11.0') {
    $prefix = $framework.Substring(3) + '.'
    $pack = Get-ChildItem -LiteralPath $referencePacks -Directory |
        Where-Object { $_.Name.StartsWith($prefix) } |
        Sort-Object { [version] ($_.Name -split '-')[0] } -Descending | Select-Object -First 1
    if (!$pack) { throw "Install the $framework reference pack." }
    $runtime = Join-Path $pack.FullName "ref/$framework/System.Runtime.dll"
    $app = Join-Path $sdk "bin/LinkedModGameplay/release_$framework"
    $modSdk = Join-Path $app 'WindEngine.Mod.dll'
    foreach ($extension in 'netmodule', 'dll') {
        $fixture = [IO.Directory]::CreateDirectory((Join-Path $out "$framework/$extension")).FullName
        $rules = Join-Path $fixture 'RewardRules.dll'
        $child = Join-Path $fixture "ExtraScore.$extension"
        $manifest = Join-Path $fixture 'LinkedScores.dll'
        $content = Join-Path $fixture 'awards.txt'
        Copy-Item -LiteralPath (Join-Path $source 'awards.txt') -Destination $content
        Compile @('/target:library', "/out:$rules", (Join-Path $source 'RewardRules.cs'))
        Compile @('/target:module', '/moduleassemblyname:LinkedScores', "/out:$child", "/reference:$modSdk", "/reference:$rules", (Join-Path $source 'ExtraScore.cs'))
        Compile @('/target:library', "/out:$manifest", "/reference:$modSdk", "/addmodule:$child", "/linkresource:$content,LinkedScores.Awards", (Join-Path $source 'LinkedScores.cs'))
        $childName = [IO.Path]::GetFileName($child)
        dotnet (Join-Path $app 'LinkedModGameplay.dll') $fixture $childName
        if ($LASTEXITCODE) { throw "Linked gameplay fixture failed for $framework/$extension." }
        if ($X86Dotnet) {
            & $X86Dotnet $x86Player $fixture $childName X86
            if ($LASTEXITCODE) { throw "Linked gameplay fixture failed with the x86 player for $framework/$extension." }
        }
    }
}
