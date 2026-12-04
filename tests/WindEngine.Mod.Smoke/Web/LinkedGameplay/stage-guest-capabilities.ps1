#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string]$SdkDirectory,
    [Parameter(Mandatory)][string]$SharpZipDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$WindowsPlayer,
    [string[]]$WindowsAssets,
    [string]$GuestContracts
)

$ErrorActionPreference = 'Stop'
$sdk = (Resolve-Path -LiteralPath $SdkDirectory).Path
$sharpZip = (Resolve-Path -LiteralPath $SharpZipDirectory).Path
$output = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$receiptPath = Join-Path $sdk 'sdk.json'
$sdkReceipt = Get-Content -LiteralPath $receiptPath -Raw | ConvertFrom-Json -AsHashtable
$sdkHash = (Get-FileHash -LiteralPath $receiptPath).Hash
if (!$WindowsPlayer) { $WindowsPlayer = "$sdk/native/NativeModAcceptance.exe" }
if (!$WindowsAssets) { $WindowsAssets = @("$sdk/consumer-build/obj/NativeModAcceptance/project.assets.json") }
if (!$GuestContracts) { $GuestContracts = "$sdk/fixtures/contracts/GuestContracts.dll" }
$player = (Resolve-Path -LiteralPath $WindowsPlayer).Path
$mods = Join-Path (Split-Path $player) 'mods'
$pe = [Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($player))
try {
    if ($pe.PEHeaders.CoffHeader.Machine -ne 'Amd64' -or $pe.PEHeaders.PEHeader.CorHeaderTableDirectory.RelativeVirtualAddress) {
        throw 'Expected a Windows x64 native player.'
    }
} finally { $pe.Dispose() }
. (Join-Path $PSScriptRoot '../../LinkedModules/verify-restored-packages.ps1')
$hashes = @{}
foreach ($package in $sdkReceipt.packages) { $hashes[$package.id] = $package.sha256 }
$null = Get-VerifiedModPackageHashes $WindowsAssets $sdkReceipt.version $hashes

$logs = [ordered]@{
    sharpzip = @('--sharpzip-rules', $sharpZip)
    'guest-contracts' = @('--guest-contracts', (Resolve-Path -LiteralPath $GuestContracts).Path)
}

$libraryName = 'ICSharpCode.SharpZipLib.dll'
$guestName = 'SharpZipRules.dll'
$libraryHash = '32EA2D0CE3512E74F1C7AD82591FE67E6B8939D76A8A4FF9C93EAD030131E71C'
$guestHash = (Get-FileHash -LiteralPath "$sharpZip/initial/SharpZipRules/$guestName").Hash

function Add-GuestCapabilityAsset([string]$source, [string]$name) {
    $relative = "guest-capabilities/$name"
    $target = Join-Path $output $relative
    $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
    Copy-Item -LiteralPath $source -Destination $target -Force
    [ordered]@{ file = $relative; sha256 = (Get-FileHash -LiteralPath $target).Hash }
}

$variants = [ordered]@{ initial = 'initial.zip'; rejected = 'corrupt.zip'; replacement = 'replacement.zip' }
$assets = @(
    foreach ($script in 'bonus.lua', 'bonus-v2.lua', 'round.js', 'ungranted.js') {
        Add-GuestCapabilityAsset "$mods/$script" $script
    }
    foreach ($variant in $variants.Keys) {
        $package = "$sharpZip/$variant/SharpZipRules"
        if ((Get-FileHash -LiteralPath "$package/$guestName").Hash -cne $guestHash -or
            (Get-FileHash -LiteralPath "$package/$libraryName").Hash -cne $libraryHash) {
            throw "The SharpZip $variant package has different guest or library bytes."
        }
        Add-GuestCapabilityAsset "$package/pickup-rules.zip" $variants[$variant]
    }
    Add-GuestCapabilityAsset "$sharpZip/initial/SharpZipRules/$guestName" $guestName
    Add-GuestCapabilityAsset "$sharpZip/initial/SharpZipRules/$libraryName" $libraryName
    Add-GuestCapabilityAsset $GuestContracts 'GuestContracts.dll'
    foreach ($case in $logs.Keys) {
        $relative = "guest-capabilities/$case.txt"
        $arguments = $logs[$case]
        & $player @arguments > "$output/$relative"
        if ($LASTEXITCODE -ne 0 -or !(Get-Item -LiteralPath "$output/$relative").Length) {
            throw "The Windows reference run for $case failed."
        }
        [ordered]@{ file = $relative; sha256 = (Get-FileHash -LiteralPath "$output/$relative").Hash }
    }
)
[ordered]@{ sdkVersion = $sdkReceipt.version; sdkReceiptSha256 = $sdkHash; files = $assets }
