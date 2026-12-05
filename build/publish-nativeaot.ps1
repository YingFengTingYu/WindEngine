#requires -Version 7.2
[CmdletBinding(DefaultParameterSetName = 'Config')]
param(
    [Parameter(Mandatory)][string]$Project,
    [Parameter(Mandatory)][ValidateSet('linux-x64','linux-arm64','linux-riscv64','linux-loongarch64',
        'linux-musl-x64','linux-musl-arm64','linux-musl-riscv64','linux-musl-loongarch64','switch-arm64')]
    [string]$Target,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(ParameterSetName = 'Config')][string]$NuGetConfig = $env:RestoreConfigFile,
    [Parameter(Mandatory, ParameterSetName = 'Feed')][string]$PackageFeed,
    [string]$ArtifactsPath
)
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') {
    throw 'The WindEngine cross-publish SDK requires Windows x64.'
}
$projectFile = (Resolve-Path -LiteralPath $Project).Path
$output = [IO.Path]::GetFullPath($OutputDirectory)
$arguments = @('publish', $projectFile, '-c', 'Release', '--disable-build-servers', '-o', $output)
if ($Target -eq 'switch-arm64') {
    $arguments += '-p:WindSwitchPackageFormat=Nro'
} else {
    $arguments += @('-r', $Target, '--self-contained', '-p:WindEnginePublishContentArchive=true')
}
if ($ArtifactsPath) { $arguments += @('--artifacts-path', [IO.Path]::GetFullPath($ArtifactsPath)) }

$generated = $null
try {
    if ($PackageFeed) {
        $feed = [Security.SecurityElement]::Escape((Resolve-Path -LiteralPath $PackageFeed).Path)
        $patterns = if ($Target -match '(riscv64|loongarch64)$') {
            foreach ($id in 'Microsoft.NETCore.App.Host','Microsoft.NETCore.App.Runtime',
                    'Microsoft.NETCore.App.Runtime.NativeAOT','Microsoft.AspNetCore.App.Runtime') {
                "<package pattern=`"$id.$Target`" />"
            }
        }
        $generated = [IO.Path]::GetTempFileName()
        @"
<configuration>
  <packageSources><clear/><add key="WindEngine" value="$feed"/><add key="nuget.org" value="https://api.nuget.org/v3/index.json"/></packageSources>
  <packageSourceMapping>
    <clear/>
    <packageSource key="WindEngine"><package pattern="WindEngine"/><package pattern="WindEngine.*"/>$patterns</packageSource>
    <packageSource key="nuget.org"><package pattern="*"/></packageSource>
  </packageSourceMapping>
</configuration>
"@ | Set-Content -LiteralPath $generated -Encoding utf8
        $NuGetConfig = $generated
    }
    if ($NuGetConfig) { $arguments += "-p:RestoreConfigFile=$((Resolve-Path -LiteralPath $NuGetConfig).Path)" }
    Push-Location -LiteralPath (Split-Path $projectFile)
    try {
        dotnet @arguments
        if ($LASTEXITCODE) { throw "NativeAOT publish failed for $Target (exit $LASTEXITCODE)." }
    } finally { Pop-Location }
} finally {
    if ($generated) { Remove-Item -LiteralPath $generated -Force }
}
