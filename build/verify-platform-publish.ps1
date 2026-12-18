#requires -Version 7.2
param(
    [ValidateSet('linux-x64','linux-arm64','linux-riscv64','linux-loongarch64','linux-musl-x64','linux-musl-arm64','linux-musl-riscv64','linux-musl-loongarch64')]
    [string[]]$Target = @('linux-x64','linux-arm64','linux-riscv64','linux-loongarch64','linux-musl-x64','linux-musl-arm64','linux-musl-riscv64','linux-musl-loongarch64'),
    [string]$PackageFeed = "$PSScriptRoot/../artifacts/packages",
    [string]$Version,
    [Alias('Platform')][ValidateSet('SDL2','SDL3','Linux')][string]$Backend = 'SDL2'
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if (!$Version) { $Version = ([xml](Get-Content "$repo/Directory.Build.props" -Raw)).Project.PropertyGroup.Version }
if ($Backend -eq 'SDL3') {
    $supported = @('linux-x64','linux-arm64')
    if (!$PSBoundParameters.ContainsKey('Target')) { $Target = $supported }
    foreach ($rid in $Target) {
        if ($rid -notin $supported) { throw "No bundled SDL3 runtime for $rid." }
    }
}
$package, $hostType = switch ($Backend) {
    'Linux' { 'WindEngine.Platforms.Linux', 'LinuxHost' }
    'SDL2'  { 'WindEngine.Hosts.SDL2', 'SdlHost' }
    'SDL3'  { 'WindEngine.Hosts.SDL3', 'SdlHost' }
}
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
        @"
    <Project Sdk="Microsoft.NET.Sdk">
      <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup>
      <ItemGroup><PackageReference Include="$package" Version="$Version" /></ItemGroup>
      <ItemGroup><None Update="probe.txt" TargetPath="wind-assets/probe.txt" CopyToOutputDirectory="Always" /></ItemGroup>
    </Project>
"@ | Set-Content "$game/Game.csproj"
        'WindEngine package consumer' | Set-Content "$game/probe.txt"
        if ($Backend -in 'SDL2','SDL3') {
            # Keep real SDL interop reachable during trimming, without opening a window during the test.
            'using {0}; if (args.Length != 0) new SdlHost(SdlWindowOptions.ForGame("Probe", "wind-probe")).Dispose();' -f $package | Set-Content "$game/Program.cs"
        } else {
            "System.Console.WriteLine(typeof($package.$hostType).FullName);" | Set-Content "$game/Program.cs"
        }
        & "$PSScriptRoot/publish-nativeaot.ps1" -Project "$game/Game.csproj" -Target $rid -PackageFeed $PackageFeed -OutputDirectory "$game/published"
        $binary = 'Game'
        $stream = [IO.File]::OpenRead("$game/published/$binary")
        try {
            $header = [byte[]]::new(64)
            if ($stream.Read($header, 0, $header.Length) -ne $header.Length) { throw "Truncated $binary" }
            $machine = @{x64=62; arm64=183; riscv64=243; loongarch64=258}[($rid -split '-')[-1]]
            if ([BitConverter]::ToUInt32($header, 0) -ne 0x464c457f -or [BitConverter]::ToUInt16($header, 18) -ne $machine) { throw "Invalid ELF for $rid" }
            if (Test-Path "$game/published/Game.dll") { throw "$rid published a managed application." }
        } finally { $stream.Dispose() }
        if (@(Get-Content "$game/publish-hooks.txt").Count -ne 1) { throw "$rid ran Publish hooks more than once." }
        if ($Backend -eq 'SDL3') {
            if (!(Test-Path "$game/published/libSDL3.so")) { throw "$rid is missing libSDL3.so." }
        } elseif (Get-ChildItem "$game/published" -Recurse -File -Filter '*SDL*.so*') {
            throw "$rid unexpectedly bundled an SDL library."
        }
        Write-Output "$Backend $rid verified"
    }
} finally {
    $env:NUGET_PACKAGES = $previousPackages
    $testRoot = (Resolve-Path -LiteralPath $root).Path
    if ([IO.Path]::GetDirectoryName($testRoot) -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
        [IO.Path]::GetFileName($testRoot) -match '^platform-consumer-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $testRoot -Recurse -Force
    }
}
