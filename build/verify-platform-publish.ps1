#requires -Version 7.2
param(
    [ValidateSet('linux-x64','linux-arm64','linux-riscv64','linux-loongarch64','linux-musl-x64','linux-musl-arm64','linux-musl-riscv64','linux-musl-loongarch64','switch-arm64')]
    [string[]]$Target = @('linux-x64','linux-arm64','linux-riscv64','linux-loongarch64','linux-musl-x64','linux-musl-arm64','linux-musl-riscv64','linux-musl-loongarch64','switch-arm64')
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$version = ([xml](Get-Content "$repo/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
$root = Join-Path "$repo/artifacts" ("platform-consumer-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $root | Out-Null
Set-Content "$root/Directory.Build.props" '<Project />'
@'
<Project>
  <Target Name="RecordPublish" AfterTargets="Publish">
    <WriteLinesToFile File="$(MSBuildProjectDirectory)/publish-hooks.txt" Lines="published" Overwrite="false" />
  </Target>
</Project>
'@ | Set-Content "$root/Directory.Build.targets"

foreach ($rid in $Target) {
    $game = New-Item -ItemType Directory "$root/$rid"
    $isSwitch = $rid -eq 'switch-arm64'
    $platform = if ($isSwitch) { 'Switch' } else { 'SDL' }
    $outputType = if ($isSwitch) { 'Library' } else { 'Exe' }
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>$outputType</OutputType></PropertyGroup>
  <ItemGroup><PackageReference Include="WindEngine.Platforms.$platform" Version="$version" /></ItemGroup>
</Project>
"@ | Set-Content "$game/Game.csproj"
    if ($isSwitch) {
        'public static class Game { [System.Runtime.InteropServices.UnmanagedCallersOnly(EntryPoint = "wind_switch_main")] public static int Main() => 0; }' | Set-Content "$game/Program.cs"
    } else {
        'System.Console.WriteLine(typeof(WindEngine.Platforms.SDL.SdlHost).FullName);' | Set-Content "$game/Program.cs"
    }
    $ridArgs = if (!$isSwitch) { '-r'; $rid }
    dotnet publish "$game/Game.csproj" -c Release @ridArgs -o "$game/published"
    if ($LASTEXITCODE) { throw "$rid publish failed." }
    $binary = if ($isSwitch) { 'Game.nro' } else { 'Game' }
    $stream = [IO.File]::OpenRead("$game/published/$binary")
    try {
        $header = [byte[]]::new(20)
        if ($stream.Read($header, 0, $header.Length) -ne $header.Length) { throw "Truncated $binary" }
        if ($isSwitch) {
            if ([Text.Encoding]::ASCII.GetString($header, 16, 4) -ne 'NRO0') { throw "Invalid NRO for $rid" }
        } else {
            $machine = @{x64=62; arm64=183; riscv64=243; loongarch64=258}[($rid -split '-')[-1]]
            if ([BitConverter]::ToUInt32($header, 0) -ne 0x464c457f -or [BitConverter]::ToUInt16($header, 18) -ne $machine) { throw "Invalid ELF for $rid" }
            if (Test-Path "$game/published/Game.dll") { throw "$rid published a managed application." }
        }
    } finally { $stream.Dispose() }
    if (@(Get-Content "$game/publish-hooks.txt").Count -ne 1) { throw "$rid ran Publish hooks more than once." }
    Write-Output "$rid verified"
}
