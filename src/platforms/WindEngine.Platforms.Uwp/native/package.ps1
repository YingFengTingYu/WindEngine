param(
    [Parameter(Mandatory)][string]$PublishDirectory,
    [Parameter(Mandatory)][string]$Manifest,
    [string]$Assets,
    [string]$GeneratedIcons,
    [Parameter(Mandatory)][ValidateSet('win-x86', 'win-x64', 'win-arm64')][string]$RuntimeIdentifier,
    [string]$Output
)
$ErrorActionPreference = 'Stop'
$publish = (Resolve-Path -LiteralPath $PublishDirectory).Path
$manifestPath = (Resolve-Path -LiteralPath $Manifest).Path
if (!$Assets -and !$GeneratedIcons) {
    throw 'Supply the MSIX Assets directory or generated icons.'
}
if (!$Output) {
    $Output = Join-Path (Split-Path $publish -Parent) 'WindEngine.msix'
}
$Output = [IO.Path]::GetFullPath($Output)
$kitRoot = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/bin'
$makeAppx = Get-ChildItem -LiteralPath $kitRoot -Directory | Sort-Object Name -Descending |
    ForEach-Object { Join-Path $_.FullName 'x64/makeappx.exe' } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (!$makeAppx) {
    throw 'Windows SDK makeappx.exe was not found.'
}
$staging = Join-Path ([IO.Path]::GetTempPath()) ('wind-msix-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $staging | Out-Null
try {
    Get-ChildItem -LiteralPath $publish | Where-Object { $_.Extension -notin '.pdb', '.msix' } |
        Copy-Item -Destination $staging -Recurse
    $stagedAssets = Join-Path $staging 'Assets'
    New-Item -ItemType Directory -Path $stagedAssets -Force | Out-Null
    if ($Assets) {
        Get-ChildItem -LiteralPath $Assets -Force | Copy-Item -Destination $stagedAssets -Recurse -Force
    }
    if ($GeneratedIcons) {
        Get-ChildItem -LiteralPath $GeneratedIcons -File -Filter '*.png' | Copy-Item -Destination $stagedAssets -Force
    }
    [xml]$document = Get-Content -LiteralPath $manifestPath -Raw
    $document.Package.Identity.SetAttribute('ProcessorArchitecture', $RuntimeIdentifier.Substring(4))
    $document.Save((Join-Path $staging 'AppxManifest.xml'))
    New-Item -ItemType Directory -Path (Split-Path $Output -Parent) -Force | Out-Null
    & $makeAppx pack /d $staging /p $Output /o
    if ($LASTEXITCODE) {
        throw "makeappx failed: $LASTEXITCODE"
    }
    Write-Output $Output
}
finally {
    $resolvedStaging = [IO.Path]::GetFullPath($staging)
    if (!$resolvedStaging.StartsWith([IO.Path]::GetFullPath([IO.Path]::GetTempPath()), [StringComparison]::OrdinalIgnoreCase) -or
        !(Split-Path $resolvedStaging -Leaf).StartsWith('wind-msix-')) {
        throw 'Invalid staging cleanup path.'
    }
    Remove-Item -LiteralPath $resolvedStaging -Recurse -Force
}
