#Requires -Version 7.4
[CmdletBinding()]
param([string] $OutputDirectory, [string] $WindRunner, [switch] $CheckAssemblyActivation)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') {
    throw 'Run this CLR 4 comparison from Windows x64 PowerShell.'
}
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-linked-modules/names' }
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$dotnet = (Get-Command dotnet).Source
$dotnetRoot = Split-Path $dotnet -Parent
$compiler = Join-Path $dotnetRoot "sdk/$(dotnet --version)/Roslyn/bincore/csc.dll"
$framework = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8/mscorlib.dll'
$pack = Get-ChildItem "$dotnetRoot/packs/Microsoft.NETCore.App.Ref" -Directory -Filter '10.*' |
    Sort-Object { [version] ($_.Name -split '-')[0] } -Descending | Select-Object -First 1
$reference = Join-Path $pack.FullName 'ref/net10.0'
$sources = @("$PSScriptRoot/ModuleNames.cs", "$PSScriptRoot/ModuleTypeDiscovery.cs")
if ($CheckAssemblyActivation) { $sources += '/define:CHECK_ASSEMBLY_ACTIVATION' }

if (!$WindRunner) {
    $sdk = Join-Path $output 'sdk'
    dotnet build "$PSScriptRoot/../CoreClrOracle/WindRunner.csproj" -c Release --artifacts-path $sdk --nologo -v:q
    if ($LASTEXITCODE) { throw 'Could not build the guest runner.' }
    $WindRunner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
}
$WindRunner = (Resolve-Path -LiteralPath $WindRunner).Path

function Compile([string[]] $Options) {
    & $dotnet $compiler /nologo /noconfig /nostdlib /optimize+ /deterministic+ @Options
    if ($LASTEXITCODE) { throw "Roslyn failed to compile $($Options[-1])." }
}
function Capture([string] $Log, [string] $Program, [string[]] $Arguments) {
    & $Program @Arguments > "$output/$Log.log" 2> "$output/$Log.stderr.log"
    if ($LASTEXITCODE) { throw "$Log failed. See $output/$Log.stderr.log." }
}
function Compare-Transcript([string] $Actual, [string] $Expected) {
    $actualLines = @(Get-Content -LiteralPath "$output/$Actual.log")
    $expectedLines = @(Get-Content -LiteralPath "$output/$Expected.log")
    if (!$expectedLines.Count -or ($actualLines -join "`n") -cne ($expectedLines -join "`n")) {
        throw "Module names differ. Compare $output/$Actual.log and $output/$Expected.log."
    }
}

$oracle = Join-Path $output 'NamesOracle.exe'
$config = Join-Path $output 'NamesOracle.runtimeconfig.json'
'{"runtimeOptions":{"framework":{"name":"Microsoft.NETCore.App","version":"10.0.0"}}}' | Set-Content $config
Compile (@("/r:$framework", '/target:exe', '/platform:x64', '/define:MODULE_NAMES_ORACLE', "/out:$oracle") + $sources)
$playerCases = @()
foreach ($kind in 'single', 'linked') {
    $directory = [IO.Directory]::CreateDirectory("$output/$kind").FullName
    $manifest = Join-Path $directory 'PackedRules.dll'
    $options = @("/r:$framework", '/target:library', '/modulename:Rules.Scope', "/out:$directory/Rules.dll")
    $arguments = @($manifest)
    $selector = 'Package'
    $dependencies = @()
    $mappedFiles = @()
    if ($kind -eq 'linked') {
        $module = Join-Path $directory 'LinkedWidget.netmodule'
        Compile @("/r:$framework", '/target:module', '/moduleassemblyname:Rules', "/out:$module", "$PSScriptRoot/LinkedWidget.cs")
        $options += "/addmodule:$module"
        $arguments += 'linked'
        $selector = 'LinkedPackage'
        $dependencies += $module
        $mappedFiles += "LinkedWidget.netmodule=$kind/LinkedWidget.netmodule"
    }
    Compile ($options + $sources)
    Copy-Item -LiteralPath "$directory/Rules.dll" -Destination $manifest -Force
    Capture "$kind/clr4" $oracle $arguments
    Capture "$kind/wind" $dotnet (@($WindRunner, $manifest, 'ModuleNames', $selector, 'default') + $dependencies)
    Compare-Transcript "$kind/wind" "$kind/clr4"
    & $dotnet $WindRunner --emit-adapter $manifest ModuleNames $selector "$directory/Adapter.dll"
    if ($LASTEXITCODE) { throw "Could not stage the $kind player adapter." }
    $columns = @("ModuleNames/$selector", "$kind/PackedRules.dll", "$kind/Adapter.dll", 'default', "$kind/clr4.log")
    $playerCases += ($columns + $mappedFiles) -join "`t"
}

$streamProbe = Join-Path $output 'StreamProbe.dll'
Compile (@("/r:$reference/System.Runtime.dll", "/r:$reference/System.Console.dll", "/r:$reference/System.Runtime.Loader.dll",
    '/target:exe', '/define:MODULE_NAMES_STREAM', "/out:$streamProbe") + $sources)
Push-Location -LiteralPath $output
try {
    Copy-Item -LiteralPath 'single/PackedRules.dll' -Destination 'PackedRules.image' -Force
    Capture 'stream-wind' $dotnet @($WindRunner, $streamProbe, 'ModuleNames', 'Stream', 'streams', '--resource', 'PackedRules.image')
    $runtimes = & $dotnet --list-runtimes
    foreach ($major in 10, 11) {
        $versions = foreach ($runtime in $runtimes) {
            if ($runtime -match "^Microsoft\.NETCore\.App ($major\.\d+\.\d+) \[") { [version] $Matches[1] }
        }
        $version = $versions | Sort-Object -Descending | Select-Object -First 1
        if (!$version) { throw "Install the .NET $major runtime." }
        $options = @('exec', '--runtimeconfig', $config, '--fx-version', "$version")
        Capture "single/desktop-$version" $dotnet ($options + @($oracle, "$output/single/PackedRules.dll"))
        Capture "stream-desktop-$version" $dotnet ($options + $streamProbe)
        Compare-Transcript 'single/wind' "single/desktop-$version"
        Compare-Transcript 'stream-wind' "stream-desktop-$version"
    }
} finally { Pop-Location }
$playerCases | Set-Content -LiteralPath "$output/cases.tsv" -Encoding utf8NoBOM
Write-Output "Module names and type discovery matched the CLR in six comparisons. Logs are in $output."
