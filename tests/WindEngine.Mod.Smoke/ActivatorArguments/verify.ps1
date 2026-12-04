#Requires -Version 7.4
param(
    [string]$OutputDirectory,
    [string]$Runner,
    [string]$X86Dotnet,
    [string]$FrozenVersion,
    [switch]$StagePlayer
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$tests = Split-Path $PSScriptRoot -Parent
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../..')).Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/activator-arguments/verification' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$flags = @('-c', 'Release', '-m:1', '--nologo', '-v:q')
$runnerProject = Join-Path $tests 'CoreClrOracle/WindRunner.csproj'
$compare = Join-Path $tests 'CoreClrOracle/compare-guest.ps1'

dotnet build (Join-Path $PSScriptRoot 'ActivatorArguments.csproj') --artifacts-path "$out/sdk" @flags
if ($LASTEXITCODE) { throw 'Building the activation guest failed.' }
if (!$Runner) {
    dotnet build $runnerProject --artifacts-path "$out/sdk" @flags
    if ($LASTEXITCODE) { throw 'Building the source runner failed.' }
    $Runner = "$out/sdk/bin/WindRunner/release/WindRunner.dll"
}
if ($FrozenVersion) {
    dotnet build $runnerProject --artifacts-path "$out/frozen" @flags "-p:ModPackageVersion=$FrozenVersion"
    if ($LASTEXITCODE) { throw 'Building the frozen runner failed.' }
    $frozen = "$out/frozen/bin/WindRunner/release/WindRunner.dll"
}

$constructorSelectors = 'GuestConstructors', 'ValueTypes', 'FrameworkConstructors', 'Validation', 'ConstructorExceptions'
$selectors = $constructorSelectors + 'AssemblyConstructors', 'AssemblyOverrides'
$desktop = [ordered]@{ x64 = 'dotnet' }
if ($X86Dotnet) { $desktop.x86 = (Resolve-Path -LiteralPath $X86Dotnet).Path }
$reports = [ordered]@{}
$suites = @(foreach ($framework in 'net10.0', 'net11.0') {
    $image = "$out/sdk/bin/ActivatorArguments/release_$framework/ActivatorArguments.dll"
    $reports[$framework] = [ordered]@{}
    foreach ($architecture in $desktop.Keys) {
        $directory = "$out/$framework/$architecture"
        & $compare -Guest $image -GuestType ActivatorArgumentCases -Runner $Runner -Cases $selectors `
            -ClrHost $desktop[$architecture] -OutputDirectory $directory | Out-Host
        $reports[$framework][$architecture] = Get-Content "$directory/comparison.json" -Raw | ConvertFrom-Json
    }
    @{ Name = "ActivatorArguments-$framework"; Guest = $image; Type = 'ActivatorArgumentCases'; Framework = $framework; Selectors = $selectors }
})

if ($FrozenVersion) {
    $directory = "$out/frozen-predecessor"
    $image = $suites[0].Guest
    try {
        & $compare -Guest $image -GuestType ActivatorArgumentCases -Runner $frozen -Cases $constructorSelectors `
            -OutputDirectory $directory | Out-Host
        throw 'The frozen runner did not reproduce the activation gap.'
    }
    catch {
        if ($_.Exception.Message -notlike 'Fixture observations differ.*') { throw }
    }
    foreach ($selector in $constructorSelectors) {
        $errors = Get-Content -LiteralPath "$directory/$selector.wind.stderr.log" -Raw
        if ($errors -notmatch "unavailable framework call 'System.Object System.Activator::CreateInstance\(System.Type,System.Object\[\]\)'") {
            throw "Unexpected frozen result for $selector. See $directory."
        }
    }
    $reports.frozen = Get-Content "$directory/comparison.json" -Raw | ConvertFrom-Json
}

foreach ($selector in $selectors) {
    $hashes = @(foreach ($framework in 'net10.0', 'net11.0') {
        foreach ($architecture in $desktop.Keys) {
            (Get-FileHash -LiteralPath "$out/$framework/$architecture/$selector.clr.stdout.log").Hash
        }
    })
    if (@($hashes | Sort-Object -Unique).Count -ne 1) { throw "Desktop observations differ for $selector by framework or architecture." }
}

$reports | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath "$out/comparison.json"
if ($StagePlayer) {
    $architecture = if ($X86Dotnet) { 'x86' } else { 'x64' }
    & (Join-Path $tests 'MemoryViews/stage-player.ps1') -Runner $Runner -Suites $suites `
        -DesktopArchitecture $architecture -OutputDirectory "$out/player"
}
Write-Output "Recorded activation results in $out/comparison.json."
