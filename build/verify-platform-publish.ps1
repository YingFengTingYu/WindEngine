#requires -Version 7.2
param(
    [ValidateSet('linux-x64','linux-arm64','linux-riscv64','linux-loongarch64','linux-musl-x64','linux-musl-arm64','linux-musl-riscv64','linux-musl-loongarch64','switch-arm64')]
    [string[]]$Target = @('linux-x64','linux-arm64','linux-riscv64','linux-loongarch64','linux-musl-x64','linux-musl-arm64','linux-musl-riscv64','linux-musl-loongarch64','switch-arm64'),
    [string]$PackageFeed = "$PSScriptRoot/../artifacts/packages"
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$version = ([xml](Get-Content "$repo/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
$root = Join-Path ([IO.Path]::GetTempPath()) ("platform-consumer-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $root | Out-Null
$previousPackages = $env:NUGET_PACKAGES
try {
    if (!$env:NUGET_PACKAGES) { $env:NUGET_PACKAGES = Join-Path $root 'packages' }
    # Make accidental SDK discovery through an ancestor NuGet.Config fail this test.
    Set-Content "$root/NuGet.Config" '<configuration><packageSources><clear/></packageSources></configuration>'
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
      <ItemGroup><None Update="probe.txt" TargetPath="wind-assets/probe.txt" CopyToOutputDirectory="Always" /></ItemGroup>
    </Project>
"@ | Set-Content "$game/Game.csproj"
        'WindEngine package consumer' | Set-Content "$game/probe.txt"
        if ($isSwitch) {
            'public static class Game { [System.Runtime.InteropServices.UnmanagedCallersOnly(EntryPoint = "wind_switch_main")] public static int Main() => 0; }' | Set-Content "$game/Program.cs"
        } else {
            'System.Console.WriteLine(typeof(WindEngine.Platforms.SDL.SdlHost).FullName);' | Set-Content "$game/Program.cs"
        }
        & "$PSScriptRoot/publish-nativeaot.ps1" -Project "$game/Game.csproj" -Target $rid -PackageFeed $PackageFeed -OutputDirectory "$game/published"
        $binary = if ($isSwitch) { 'Game.nro' } else { 'Game' }
        $stream = [IO.File]::OpenRead("$game/published/$binary")
        try {
            $header = [byte[]]::new(64)
            if ($stream.Read($header, 0, $header.Length) -ne $header.Length) { throw "Truncated $binary" }
            if ($isSwitch) {
                if ([Text.Encoding]::ASCII.GetString($header, 16, 4) -ne 'NRO0') { throw "Invalid NRO for $rid" }
                $assetOffset = [BitConverter]::ToUInt32($header, 24)
                $stream.Position = $assetOffset
                if ($stream.Read($header, 0, 56) -ne 56) { throw 'Truncated NRO assets.' }
                $romfsOffset = [BitConverter]::ToUInt64($header, 40)
                $romfsSize = [BitConverter]::ToUInt64($header, 48)
                if ([Text.Encoding]::ASCII.GetString($header, 0, 4) -ne 'ASET' -or !$romfsOffset -or !$romfsSize -or
                    $assetOffset + $romfsOffset + $romfsSize -gt $stream.Length) { throw 'Invalid embedded RomFS.' }
            } else {
                $machine = @{x64=62; arm64=183; riscv64=243; loongarch64=258}[($rid -split '-')[-1]]
                if ([BitConverter]::ToUInt32($header, 0) -ne 0x464c457f -or [BitConverter]::ToUInt16($header, 18) -ne $machine) { throw "Invalid ELF for $rid" }
                if (Test-Path "$game/published/Game.dll") { throw "$rid published a managed application." }
            }
        } finally { $stream.Dispose() }
        if (@(Get-Content "$game/publish-hooks.txt").Count -ne 1) { throw "$rid ran Publish hooks more than once." }
        Write-Output "$rid verified"
    }
} finally {
    $env:NUGET_PACKAGES = $previousPackages
    $testRoot = (Resolve-Path -LiteralPath $root).Path
    if ([IO.Path]::GetDirectoryName($testRoot) -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
        [IO.Path]::GetFileName($testRoot) -match '^platform-consumer-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $testRoot -Recurse -Force
    }
}
