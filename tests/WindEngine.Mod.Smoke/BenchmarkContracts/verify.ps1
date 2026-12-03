param([switch]$Full, [string]$PackageVersion, [string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
$revision = '9a8ce810b75da72cc0c0e55c2c21480f9287c64c'
$relative = 'src/tests/managed-net10/ManagedNet10.Benchmarks'
$work = Join-Path $repo 'artifacts/benchmark-contracts'
$build = if ($PackageVersion) { $PackageVersion } else { 'source' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $work "$build/$(if ($Full) { 'full' } else { 'smoke' })" }
$source = Join-Path $work 'source'
$null = New-Item -ItemType Directory -Force $source, $OutputDirectory
$hashes = @{
    'Program.cs' = '98E59E7915C5CD9985BFE39B0D154C36CA2D5A75F266E821BA82B8B5E2440EA6'
    'ManagedNet10.Benchmarks.csproj' = '9F997EEC4991D3C7F0AF86936877CC6C66E628655FF2935F7B77403D86FF9729'
}
foreach ($name in $hashes.Keys) {
    $path = Join-Path $source $name
    if (!(Test-Path -LiteralPath $path)) {
        $cached = Join-Path $repo "artifacts/coreclr-contracts/source/$relative/$name"
        if (Test-Path -LiteralPath $cached) { Copy-Item -LiteralPath $cached -Destination $path }
        else { Invoke-WebRequest "https://raw.githubusercontent.com/focus-creative-games/leanclr/$revision/$relative/$name" -OutFile $path }
    }
    if ((Get-FileHash -LiteralPath $path).Hash -ne $hashes[$name]) { throw "Pinned source checksum mismatch for $name" }
}
$dll = Join-Path $work 'upstream/ManagedNet10.Benchmarks.dll'
dotnet build (Join-Path $source 'ManagedNet10.Benchmarks.csproj') -c Release -o (Split-Path $dll) -p:ImportDirectoryBuildProps=false -p:ImportDirectoryBuildTargets=false --nologo -v:q
if ($LASTEXITCODE) { throw 'Upstream assembly build failed.' }
$arguments = @($dll, (Join-Path $OutputDirectory 'checksums.json'), $build)
if ($Full) { $arguments += '--full' }
$options = @('--artifacts-path', (Join-Path $work "sdk/$build"))
if ($PackageVersion) { $options += "-p:BenchmarkPackageVersion=$PackageVersion" }
dotnet run --project (Join-Path $PSScriptRoot 'BenchmarkContracts.csproj') -c Release @options -- @arguments
if ($LASTEXITCODE) { throw 'Benchmark checksum comparison failed.' }
