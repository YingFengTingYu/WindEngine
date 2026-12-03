param(
    [Parameter(Mandatory)][string]$BundleDirectory,
    [string]$WinX64PlayerDirectory,
    [string]$WinX86PlayerDirectory,
    [string]$WebSiteDirectory,
    [string]$ManagedPlayerDirectory,
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
if (!$WinX64PlayerDirectory -and !$WinX86PlayerDirectory -and !$WebSiteDirectory -and !$ManagedPlayerDirectory) {
    throw 'Specify at least one published player, site or managed player directory.'
}
$bundle = (Resolve-Path -LiteralPath $BundleDirectory).Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path (Split-Path $bundle) 'results' }
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
foreach ($sourceDirectory in @($WinX64PlayerDirectory, $WinX86PlayerDirectory, $WebSiteDirectory, $ManagedPlayerDirectory)) {
    if (!$sourceDirectory) { continue }
    $relative = [IO.Path]::GetRelativePath((Resolve-Path -LiteralPath $sourceDirectory).Path, $output)
    if (![IO.Path]::IsPathRooted($relative) -and $relative -notmatch '^\.\.(?:[\\/]|$)') {
        throw 'Choose an output directory outside the input player or site.'
    }
}
$output = [IO.Directory]::CreateDirectory($output).FullName
$manifest = Get-Content -Raw -LiteralPath (Join-Path $bundle 'manifest.json') | ConvertFrom-Json
$guest = Join-Path $bundle 'CSharpAwards.dll'
$negative = Join-Path $bundle 'negative.lua'
if ((Get-ReplayDigest $guest) -cne $manifest.guestSha256 -or (Get-ReplayDigest $negative) -cne $manifest.negativeLuaSha256) {
    throw 'The staged guest or Lua control differs from the manifest.'
}

function Verify-Player([string]$Directory, [string]$Target, [string]$ExpectedMachine) {
    $player = (Resolve-Path -LiteralPath $Directory).Path
    $managed = $Target -eq 'managed'
    $fileName = if ($managed) { 'Hello.Mod.Game.dll' } else { 'Hello.Mod.Game.exe' }
    $source = Join-Path $player $fileName
    $digest = Get-ReplayDigest $source
    if (!$managed) {
        $pe = [System.Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($source))
        try {
            if ($pe.PEHeaders.CoffHeader.Machine -ne $ExpectedMachine -or $pe.PEHeaders.CorHeader) {
                throw "$source is not a native $ExpectedMachine player."
            }
        }
        finally { $pe.Dispose() }
    }

    $isolated = [IO.Directory]::CreateDirectory((Join-Path $output "$Target-$([Guid]::NewGuid().ToString('N'))")).FullName
    Get-ChildItem -Force -LiteralPath $player | Copy-Item -Destination $isolated -Recurse
    $image = Join-Path $isolated $fileName
    $targetGuest = Join-Path $isolated 'mods/CSharpAwards/CSharpAwards.dll'
    if (!(Test-Path -LiteralPath $targetGuest -PathType Leaf)) { throw "$player does not contain the coin-game C# mod." }
    Copy-Item -LiteralPath $guest -Destination $targetGuest -Force
    if ((Get-ReplayDigest $image) -cne $digest -or (Get-ReplayDigest $targetGuest) -cne $manifest.guestSha256) {
        throw "Staged $Target inputs differ from the manifest or original player."
    }
    $program = if ($managed) { (Get-Command dotnet).Source } else { $image }
    $arguments = if ($managed) { @($image) } else { @() }
    $positive = Invoke-ReplayProcess $program $arguments $isolated (Join-Path $output "$Target-positive")
    $expected = @($manifest.frames) + @($manifest.passMarker)
    if ($positive.exit -ne 0 -or ($positive.lines -join "`n") -cne ($expected -join "`n")) {
        throw "$Target positive replay differed. See $output/$Target-positive.*.log."
    }

    Copy-Item -LiteralPath $negative -Destination (Join-Path $isolated 'mods/bonus-v2.lua') -Force
    $blocked = Invoke-ReplayProcess $program $arguments $isolated (Join-Path $output "$Target-negative")
    $expectedPrefix = @($manifest.frames | Select-Object -First $manifest.negativeFrameCount) -join "`n"
    if ($blocked.exit -eq 0 -or ($blocked.lines -join "`n") -cne $expectedPrefix -or !$blocked.errorText.Contains($manifest.deniedDiagnostic)) {
        throw "$Target denial replay differed. See $output/$Target-negative.*.log."
    }
    Write-Host "$Target passed $($manifest.frames.Count) game frames and the default capability denial."
    [ordered]@{ target = $Target; playerSha256 = $digest; guestSha256 = $manifest.guestSha256;
        positiveExit = $positive.exit; negativeExit = $blocked.exit; frames = $manifest.frames.Count; negativeFrames = $blocked.lines.Count }
}

$results = @(
    if ($WinX64PlayerDirectory) { Verify-Player $WinX64PlayerDirectory 'win-x64' 'Amd64' }
    if ($WinX86PlayerDirectory) { Verify-Player $WinX86PlayerDirectory 'win-x86' 'I386' }
    if ($ManagedPlayerDirectory) { Verify-Player $ManagedPlayerDirectory 'managed' '' }
    if ($WebSiteDirectory) {
        $site = (Resolve-Path -LiteralPath $WebSiteDirectory).Path
        node (Join-Path $PSScriptRoot 'run-browser.mjs') $site $bundle $output | Out-Host
        if ($LASTEXITCODE) { throw 'Browser replay failed.' }
        Get-Content -Raw -LiteralPath (Join-Path $output 'browser-wasm.json') | ConvertFrom-Json
    }
)
ConvertTo-Json -InputObject $results -Depth 7 | Set-Content -LiteralPath (Join-Path $output 'results.json') -Encoding utf8
