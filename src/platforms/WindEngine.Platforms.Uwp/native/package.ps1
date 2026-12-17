param(
    [Parameter(Mandatory)][string]$PublishDirectory,
    [Parameter(Mandatory)][string]$Manifest,
    [string]$TitleList,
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
$work = Join-Path ([IO.Path]::GetTempPath()) ('wind-msix-' + [Guid]::NewGuid().ToString('N'))
$staging = Join-Path $work 'package'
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
    if ($TitleList) {
        $makePri = Join-Path (Split-Path $makeAppx -Parent) 'makepri.exe'
        $strings = Join-Path $work 'strings'
        $config = Join-Path $work 'priconfig.xml'
        $index = Join-Path $staging 'resources.pri'
        # Use only the current build's languages. Never index arbitrary files in obj or the game payload.
        foreach ($file in Get-Content -LiteralPath $TitleList) {
            if ($file -notmatch '^lang-[a-zA-Z0-9-]+/Resources\.resw$') { throw "Invalid title resource path: $file" }
            $target = Join-Path $strings $file
            New-Item -ItemType Directory -Path (Split-Path $target -Parent) -Force | Out-Null
            Copy-Item -LiteralPath (Join-Path (Split-Path $TitleList -Parent) $file) -Destination $target
        }
        if (Test-Path -LiteralPath $index) { Copy-Item -LiteralPath $index -Destination $strings }
        & $makePri createconfig /cf $config /dq und /o
        if ($LASTEXITCODE) { throw "makepri createconfig failed: $LASTEXITCODE" }
        [xml]$pri = Get-Content -LiteralPath $config -Raw
        # This is a standalone MSIX. Keep every language in the main PRI instead of split packages.
        $null = $pri.resources.RemoveChild($pri.resources.packaging)
        $pri.Save($config)
        & $makePri new /pr $strings /cf $config /in $document.Package.Identity.Name /of $index /o
        if ($LASTEXITCODE) { throw "makepri new failed: $LASTEXITCODE" }
    }
    New-Item -ItemType Directory -Path (Split-Path $Output -Parent) -Force | Out-Null
    & $makeAppx pack /d $staging /p $Output /o
    if ($LASTEXITCODE) {
        throw "makeappx failed: $LASTEXITCODE"
    }
    Write-Output $Output
}
finally {
    $resolvedStaging = [IO.Path]::GetFullPath($work)
    if (!$resolvedStaging.StartsWith([IO.Path]::GetFullPath([IO.Path]::GetTempPath()), [StringComparison]::OrdinalIgnoreCase) -or
        !(Split-Path $resolvedStaging -Leaf).StartsWith('wind-msix-')) {
        throw 'Invalid staging cleanup path.'
    }
    Remove-Item -LiteralPath $resolvedStaging -Recurse -Force
}
