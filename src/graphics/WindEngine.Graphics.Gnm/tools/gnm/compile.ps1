#requires -Version 7.3
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][string]$OutputFile,
    [string]$Cache = "$env:LOCALAPPDATA/WindEngine/Gnm",
    [switch]$Check
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$ProgressPreference = 'SilentlyContinue'
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64') {
    throw 'The GNM shader toolchain requires Windows x64.'
}

# Keep the verified archives. Run the compiler from an isolated extraction.
function Expand-WindGnmTool([string]$Url, [string]$Digest) {
    $archive = Join-Path $Cache ([IO.Path]::GetFileName($Url))
    if (!(Test-Path -LiteralPath $archive)) {
        $download = Join-Path $temp 'download'
        Write-Host "Downloading $Url"
        # Do not let a partial download populate the shared cache.
        curl.exe --fail --location --silent --show-error --retry 4 --retry-all-errors --connect-timeout 30 --speed-limit 1024 --speed-time 120 --max-time 1800 --output $download $Url
        if ((Get-FileHash -LiteralPath $download).Hash -ne $Digest) {
            throw "Unexpected SHA-256 for $Url"
        }
        [IO.File]::Move($download, $archive, $true)
    }
    if ((Get-FileHash -LiteralPath $archive).Hash -ne $Digest) {
        throw "Invalid GNM compiler archive. Replace $archive with the verified file from $Url."
    }
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, $temp)
}

$Cache = [IO.Path]::GetFullPath($Cache, $PWD.ProviderPath)
$temp = [IO.Directory]::CreateTempSubdirectory('wind-gnm-').FullName
try {
    [void][IO.Directory]::CreateDirectory($Cache)
    Expand-WindGnmTool 'https://www.python.org/ftp/python/3.14.11/python-3.14.11-embed-amd64.zip' '52b9775fe08eb7344068fb2ea161482cd78fdccbbe921603271cd60aaaec5964'
    Expand-WindGnmTool 'https://files.pythonhosted.org/packages/be/f7/19e2a09c62809c9e63bbd14ce71fb92c6ff7b7b3045741bb00c781efc3c9/llvmlite-0.47.0-cp314-cp314-win_amd64.whl' '694e3c2cdc472ed2bd8bd4555ca002eec4310961dd58ef791d508f57b5cc4c94'
    $OutputFile = [IO.Path]::GetFullPath($OutputFile, $PWD.ProviderPath)
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($OutputFile))
    $options = @()
    if ($Check) { $options += '--check' }
    & "$temp/python.exe" -I -B "$PSScriptRoot/../../Native/Shaders/windfx/convert.py" $Source $OutputFile @options
} finally {
    $folder = Get-Item -LiteralPath $temp -Force
    if ($folder.Name.StartsWith('wind-gnm-') -and $folder.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath())) {
        Remove-Item -LiteralPath $folder.FullName -Recurse -Force
    }
}
