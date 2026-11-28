param([string]$Version)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if (!$Version) {
    $Version = ([xml](Get-Content -LiteralPath (Join-Path $repo 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
}

$consumer = Join-Path $repo ('artifacts/hotfix-consumer-' + [Guid]::NewGuid().ToString('N'))
$game = Join-Path $consumer 'Game'
$hostProject = Join-Path $consumer 'Host'
$baseline = Join-Path $consumer 'baseline'
$patch = Join-Path $consumer 'reward.patch'
$published = Join-Path $consumer 'published'
New-Item -ItemType Directory -Path $game,$hostProject | Out-Null
Set-Content -LiteralPath (Join-Path $consumer 'Directory.Build.props') '<Project />'
Set-Content -LiteralPath (Join-Path $consumer 'Directory.Build.targets') '<Project />'

@"
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <TargetFramework>net10.0</TargetFramework>
    </PropertyGroup>
    <ItemGroup>
        <PackageReference Include="WindEngine.Hotfix.ILRuntime" Version="$Version" />
    </ItemGroup>
</Project>
"@ | Set-Content -LiteralPath (Join-Path $game 'Game.csproj')
@'
using ILRuntime.Runtime;

[ILRuntimePatch]
public static class RewardRules
{
    public static int Reward(int amount) => amount + 1;
}
'@ | Set-Content -LiteralPath (Join-Path $game 'RewardRules.cs')
@'
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <TargetFramework>net10.0</TargetFramework>
        <OutputType>Exe</OutputType>
        <PublishAot>true</PublishAot>
    </PropertyGroup>
    <ItemGroup>
        <ProjectReference Include="../Game/Game.csproj" />
    </ItemGroup>
</Project>
'@ | Set-Content -LiteralPath (Join-Path $hostProject 'Host.csproj')
@'
using System;
using System.IO;
using WindEngine.Hotfix.ILRuntime;

if (RewardRules.Reward(39) != 40)
    throw new InvalidOperationException("The shipped reward is incorrect.");

using var session = new HotfixSession();
using var patch = File.OpenRead(args[0]);
if (!session.TryApply(typeof(RewardRules).Assembly, patch) || RewardRules.Reward(39) != 42)
    throw new InvalidOperationException("The patch did not replace the shipped reward.");

Console.WriteLine("PASS NuGet-only NativeAOT consumer: reward 40 -> 42.");
'@ | Set-Content -LiteralPath (Join-Path $hostProject 'Program.cs')

$publishLog = Join-Path $consumer 'native-publish.log'
function Publish-Host {
    dotnet publish (Join-Path $hostProject 'Host.csproj') -c Release -r win-x64 -o $published '-p:WindHotfixMode=Baseline' "-p:WindHotfixBaselineDirectory=$baseline" *> $publishLog
    if ($LASTEXITCODE -ne 0) {
        Get-Content -LiteralPath $publishLog -Tail 30
        throw "NativeAOT publish failed: $publishLog"
    }
}

Publish-Host
$baselineHash = Join-Path $baseline 'Game.hash'
$baselineTime = (Get-Item -LiteralPath $baselineHash).LastWriteTimeUtc
Publish-Host
if ((Get-Item -LiteralPath $baselineHash).LastWriteTimeUtc -ne $baselineTime) {
    throw 'An unchanged publish rewrote the hotfix baseline.'
}

$exe = Join-Path $published 'Host.exe'
$exeHash = (Get-FileHash -LiteralPath $exe).Hash
$gameProject = Join-Path $game 'Game.csproj'
$outputAssembly = Join-Path $game 'bin/Release/net10.0/Game.dll'
$injectedHash = (Get-FileHash -LiteralPath $outputAssembly).Hash
dotnet build $gameProject -c Release
if ($LASTEXITCODE -ne 0) { throw 'Ordinary managed build failed.' }
if ((Get-FileHash -LiteralPath $outputAssembly).Hash -eq $injectedHash -or
    (Test-Path -LiteralPath (Join-Path $game 'bin/Release/net10.0/Game.wind-hotfix.hash'))) {
    throw 'The ordinary managed build reused the injected baseline.'
}

$sourceFile = Join-Path $game 'RewardRules.cs'
(Get-Content -LiteralPath $sourceFile -Raw).Replace('amount + 1', 'amount + 3') | Set-Content -LiteralPath $sourceFile
dotnet build $gameProject -c Release -t:WindHotfixPatch "-p:WindHotfixBaselineHash=$baselineHash" "-p:WindHotfixPatchFile=$patch"
if ($LASTEXITCODE -ne 0) { throw 'Patch compilation failed.' }

& $exe $patch
if ($LASTEXITCODE -ne 0) { throw 'NativeAOT patch verification failed.' }
if ((Get-FileHash -LiteralPath $exe).Hash -ne $exeHash) { throw 'Patch generation changed the published executable.' }
if (Test-Path -LiteralPath (Join-Path $published 'PatchTool.dll')) { throw 'The build tool was copied into the player.' }
if (!(Test-Path -LiteralPath (Join-Path $published 'licenses/ILRuntime/LICENSE.md'))) { throw 'The published player is missing the ILRuntime notice.' }

Write-Host "Verification output: $consumer"
