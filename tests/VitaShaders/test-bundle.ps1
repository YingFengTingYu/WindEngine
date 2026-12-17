#requires -Version 7.3
param([string]$Version)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path "$PSScriptRoot/../..").Path
if (!$Version) { $Version = ([xml](Get-Content "$root/Directory.Build.props" -Raw)).Project.PropertyGroup.Version }
# Evaluate the targets alone so this check doesn't require other platforms' workloads.
$targets = "$root/tools/WindEngine.Build/buildTransitive/WindEngine.Build.targets"
foreach ($tfm in 'net10.0', 'net11.0', 'net10.0-windows', 'net10.0-android', 'net10.0-switch', 'net11.0-vita', 'net11.0-vita1.0') {
    $result = dotnet msbuild $targets -nologo "-p:TargetFramework=$tfm" '-getProperty:_WindEffectArgs,_WindPackRuntimeArgs' |
        ConvertFrom-Json
    $argsForTarget = $result.Properties
    if ($tfm -like 'net11.0-vita*') {
        if ($argsForTarget._WindEffectArgs -ne '--effect-target gxm' -or
            $argsForTarget._WindPackRuntimeArgs.Trim() -ne 'exec --roll-forward Major') {
            throw "Missing Vita defaults for $tfm"
        }
    }
    elseif ($argsForTarget._WindEffectArgs -or $argsForTarget._WindPackRuntimeArgs) {
        throw "Unexpected WindPack overrides for $tfm"
    }
}
Write-Host 'PASS WindPack target defaults'
$dir = Join-Path $root ("artifacts/vita/bundle-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path "$dir/assets" -Force | Out-Null
Push-Location $dir
try {
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0-vita</TargetFramework>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="WindEngine.Build" Version="$Version" PrivateAssets="all" />
    <PackageReference Include="WindEngine" Version="$Version" />
    <WindResource Include="assets/check.pack.json" />
  </ItemGroup>
</Project>
"@ | Set-Content Check.csproj
    'System.Console.WriteLine("WindFX");' | Set-Content Program.cs
    @"
{
  "package":"check", "namespace":"Check.Content", "class":"CheckResources", "compress":false,
  "resources":[{"id":"Sample","group":"effects","type":"wind.effect","source":"Sample.windfx"}]
}
"@ | Set-Content assets/check.pack.json
    $sample = "$root/tests/VitaSlang"
    $descriptor = Get-Content "$sample/Sample.windfx.json" -Raw | ConvertFrom-Json
    $descriptor.PSObject.Properties.Remove('Targets')
    $descriptor | ConvertTo-Json -Depth 10 | Set-Content assets/Sample.windfx.json
    $source = Get-Content "$sample/Sample.slang" -Raw
    $source | Set-Content assets/Sample.slang
    function Get-EffectBundleHash {
        dotnet build Check.csproj -c Release | Out-Host
        $file = @(Get-ChildItem obj/Release/net11.0-vita/wind/assets/*.bundle)
        if ($file.Count -ne 1) { throw "Expected one bundle, found $($file.Count)" }
        $bytes = [IO.File]::ReadAllBytes($file[0].FullName)
        if (![Text.Encoding]::ASCII.GetString($bytes).Contains("GXP`0")) { throw 'Missing GXP' }
        (Get-FileHash $file[0].FullName).Hash
    }
    $before = Get-EffectBundleHash
    $source.Replace('Gain.y * 4', 'Gain.y * 3') | Set-Content assets/Sample.slang
    $after = Get-EffectBundleHash
    if ($before -eq $after) { throw 'Slang edit was ignored' }
    if ((Get-EffectBundleHash) -ne $after) { throw 'Identical input changed the bundle' }
    if (Test-Path assets/Sample.windfx) { throw 'Build wrote into the source tree' }
    Write-Host "PASS automatic Vita GXP and incremental rebuild ($before -> $after)"
}
finally { Pop-Location }
