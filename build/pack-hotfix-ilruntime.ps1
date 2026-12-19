param(
    [string]$Version,
    [string]$OutputDirectory = "$PSScriptRoot/../artifacts/packages"
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if (!$Version) {
    $Version = ([xml](Get-Content -LiteralPath (Join-Path $repo 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
}

$revision = '7473e4daab05e5989fbca6ffde894a9284bce18b'
$work = Join-Path $repo 'artifacts/hotfix-ilruntime'
$source = Join-Path $work "ILRuntime-$revision"
$tool = Join-Path $work 'tools'
$feed = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $work,$feed -Force | Out-Null

if (!(Test-Path -LiteralPath (Join-Path $source 'ILRuntime/ILRuntime.csproj'))) {
    $archive = Join-Path $work "ILRuntime-$revision.zip"
    Invoke-WebRequest -Uri "https://codeload.github.com/Ourpalm/ILRuntime/zip/$revision" -OutFile $archive -MaximumRetryCount 3
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, $work, $true)
}

$dependencies = @{
    'ILRuntime.Mono.Cecil.dll' = 'bbf255bccd0ad914ffe87e27c49b5a07f44fdfcf8687474bc8c06db06a3b88ea'
    'ILRuntime.Mono.Cecil.Pdb.dll' = '4b7e07fb7996825d9e96046eb91b224c7153644865091d9adec7880308a6fbea'
}
foreach ($name in $dependencies.Keys) {
    $relativePath = "Dependencies/netstandard2.0/$name"
    $file = Join-Path $source $relativePath
    $expectedHash = $dependencies[$name]
    if ((Test-Path -LiteralPath $file) -and (Get-FileHash -LiteralPath $file).Hash -eq $expectedHash) { continue }

    $download = "$file.download"
    Invoke-WebRequest -Uri "https://media.githubusercontent.com/media/Ourpalm/ILRuntime/$revision/$relativePath" -OutFile $download -MaximumRetryCount 3
    if ((Get-FileHash -LiteralPath $download).Hash -ne $expectedHash) {
        throw "Checksum mismatch for $name."
    }
    Move-Item -LiteralPath $download -Destination $file -Force
}

$sourceOption = "-p:WindHotfixSource=$source"
dotnet build (Join-Path $repo 'tools/WindEngine.Hotfix.PatchTool/WindEngine.Hotfix.PatchTool.csproj') -c Release -o $tool $sourceOption "-p:Version=$Version"
if ($LASTEXITCODE -ne 0) { throw 'PatchTool build failed.' }

dotnet pack (Join-Path $repo 'src/hotfix/WindEngine.Hotfix.ILRuntime/WindEngine.Hotfix.ILRuntime.csproj') -c Release -o $feed $sourceOption "-p:WindHotfixToolDirectory=$tool" "-p:Version=$Version"
if ($LASTEXITCODE -ne 0) { throw 'Hotfix package build failed.' }
