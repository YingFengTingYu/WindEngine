#Requires -Version 7.4
[CmdletBinding()]
param(
    [string]$OutputDirectory = "$PSScriptRoot/../../../artifacts/mod-sharpzip-rules",
    [string]$Runner,
    [string]$WindEngineVersion,
    [switch]$UsePackagedBackend,
    [switch]$OracleOnly,
    [string]$Player
)

$ErrorActionPreference = 'Stop'
if ($UsePackagedBackend -and !$WindEngineVersion) { throw 'Specify -WindEngineVersion with -UsePackagedBackend.' }
. "$PSScriptRoot/../AssemblyTypes/PlayerReplay/common.ps1"
$dotnet = (Get-Command dotnet).Source
$out = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$build = @('-c', 'Release', '--artifacts-path', "$out/sdk", '-m:1', '--nologo', '-v:q')
$version = @(if ($WindEngineVersion) { "-p:WindEngineVersion=$WindEngineVersion" })

& $dotnet build "$PSScriptRoot/SharpZipRules.csproj" @build @version
if ($LASTEXITCODE) { throw 'Could not build the SharpZipLib guest.' }
if (!$Runner) {
    $backendVersion = @(if ($UsePackagedBackend) { "-p:ModPackageVersion=$WindEngineVersion" })
    & $dotnet build "$PSScriptRoot/../CoreClrOracle/WindRunner.csproj" @build @backendVersion
    if ($LASTEXITCODE) { throw 'Could not build the interpreter runner.' }
    $Runner = "$out/sdk/bin/WindRunner/release/WindRunner.dll"
}
$Runner = (Resolve-Path -LiteralPath $Runner).Path

$source = "$out/sdk/bin/SharpZipRules/release"
$guest = "$source/SharpZipRules.dll"
$libraryName = 'ICSharpCode.SharpZipLib.dll'
$library = "$source/$libraryName"
$expectedHash = '32EA2D0CE3512E74F1C7AD82591FE67E6B8939D76A8A4FF9C93EAD030131E71C'
if ((Get-ReplayDigest $library) -cne $expectedHash) {
    throw 'The restored SharpZipLib DLL differs from the frozen 1.4.2 net6.0 asset.'
}

function New-RuleArchive([string]$name, [string]$content, [switch]$OnlyRule, [switch]$OmitRule) {
    $path = Join-Path $out $name
    $file = [IO.File]::Create($path)
    try {
        $zip = [IO.Compression.ZipArchive]::new($file, [IO.Compression.ZipArchiveMode]::Create)
        try {
            if (!$OnlyRule) { Write-RuleEntry $zip 'notes.txt' 'Coins for the final round' }
            if (!$OmitRule) { Write-RuleEntry $zip '规则/pickup.txt' $content }
        }
        finally { $zip.Dispose() }
    }
    finally { $file.Dispose() }
}

function Write-RuleEntry($zip, [string]$name, [string]$content) {
    $entry = $zip.CreateEntry($name, [IO.Compression.CompressionLevel]::Optimal)
    $entry.LastWriteTime = [DateTimeOffset]::new(2026, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
    $stream = $entry.Open()
    try {
        $bytes = [Text.Encoding]::UTF8.GetBytes($content)
        $stream.Write($bytes, 0, $bytes.Length)
    }
    finally { $stream.Dispose() }
}

New-RuleArchive 'pickup-rules.zip' "coins-v1`npickup-bonus=3`n"
New-RuleArchive 'update.zip' "coins-v1`npickup-bonus=8`n"
New-RuleArchive 'bad-rule.zip' "coins-v1`npickup-bonus=99`n"
New-RuleArchive 'oversized.zip' ('X' * 65)
New-RuleArchive 'missing.zip' '' -OmitRule
New-RuleArchive 'bad-crc.zip' "coins-v1`npickup-bonus=8`n" -OnlyRule
$damaged = [IO.File]::ReadAllBytes("$out/bad-crc.zip")
$damaged[14] = $damaged[14] -bxor 1 # CRC in the first ZIP local header.
[IO.File]::WriteAllBytes("$out/bad-crc.zip", $damaged)
$rules = 'pickup-rules.zip', 'update.zip', 'bad-crc.zip', 'bad-rule.zip', 'oversized.zip', 'missing.zip'
$resourceArgs = foreach ($rule in $rules) { '--resource'; $rule }

$expected = @(
    'loaded 3, 8'
    'scored 34, 39, 41, 26'
    'rejected bad CRC'
    'rejected invalid rule'
    'rejected oversized rule'
    'rejected missing entry'
    'rejected missing archive'
    'encoding 0 C3A9'
    'encoding 1200 E900'
    'encoding 1201 00E9'
    'encoding 12000 E9000000'
    'encoding 12001 000000E9'
    'encoding 20127 3F'
    'encoding 28591 E9'
    'encoding 65001 C3A9'
    'unavailable encoding 437'
    'unavailable encoding 65000'
    'out-of-range encoding -1'
    'out-of-range encoding 65536'
    'reserved encoding 42'
)
$clr = Invoke-ReplayProcess $dotnet @($guest) $out "$out/desktop"
if ($clr.exit -or $clr.errorText -or ($clr.lines -join "`n") -cne ($expected -join "`n")) {
    throw "Unexpected CLR result. See $out/desktop.*.log."
}
$wind = Invoke-ReplayProcess $dotnet (@($Runner, $guest, 'Awards', 'Observe', 'default', $library) + $resourceArgs) $out "$out/wind"
if ($wind.exit -or $wind.errorText -or ($wind.lines -join "`n") -cne ($clr.lines -join "`n")) {
    throw "The interpreter differed from the CLR. See $out/wind.*.log."
}
Write-Output "PASS SharpZipLib observations matched the desktop CLR. Logs at $out."
if ($OracleOnly) { return }

$staged = [IO.Directory]::CreateDirectory("$out/replay").FullName
$packages = [ordered]@{ initial = 'pickup-rules.zip'; rejected = 'bad-crc.zip'; replacement = 'update.zip' }
foreach ($variant in $packages.Keys) {
    $package = [IO.Directory]::CreateDirectory("$staged/$variant/SharpZipRules").FullName
    Copy-Item -LiteralPath $guest, $library -Destination $package
    Copy-Item -LiteralPath "$out/$($packages[$variant])" -Destination "$package/pickup-rules.zip"
}

if (!$Player) {
    $backend = if ($UsePackagedBackend) { '-p:UseSourceModBackend=false' } else { '-p:UseSourceModBackend=true' }
    $publish = @('-r', 'win-x64', '--self-contained', 'false', '-p:PublishAot=false', $backend,
        '-p:IncludeSharpZipRulesReplay=true', '-o', "$out/player")
    & $dotnet publish "$PSScriptRoot/../../../samples/Hello/examples/Hello.Mod.Game/Hello.Mod.Game.csproj" @build @version @publish
    if ($LASTEXITCODE) { throw 'Could not publish the managed Windows x64 game.' }
    $Player = "$out/player/Hello.Mod.Game.exe"
}
$Player = (Resolve-Path -LiteralPath $Player).Path
$playerArgs = @('--sharpzip-rules', $staged)
$command = $Player
if ($Player.EndsWith('.dll', [StringComparison]::OrdinalIgnoreCase)) {
    $command = $dotnet
    $playerArgs = @($Player) + $playerArgs
}

$game = Invoke-ReplayProcess $command $playerArgs $out "$out/game"
$awards = [ordered]@{
    'Idle' = 0; 'Base game' = 11; '+ Lua' = 14; '+ JavaScript' = 28; '+ C# DLL' = 34
    'Reject corrupt ZIP' = 34; 'Reload C# DLL' = 39; 'Reload Lua' = 41; 'Unload JavaScript' = 26
    'Unload C# DLL' = 15; 'Unload Lua' = 11; 'Deny ungranted API' = 11; 'Resume base game' = 11
}
$total = 0
$expectedFrames = foreach ($stage in $awards.Keys) {
    $award = $awards[$stage]
    if ($stage -cne 'Deny ungranted API') { $total += $award }
    '{0,-22} award={1,2} total={2,3} bar={1,2}px' -f $stage, $award, $total
}
$expectedGame = $expectedFrames + 'PASS WindEngine player Mod game loop'
if ($game.exit -or $game.errorText -or ($game.lines -join "`n") -cne ($expectedGame -join "`n")) {
    throw "The published game did not match the expected frames. See $out/game.*.log."
}
Write-Output "PASS Published-game replay verified $($awards.Count) frames and a final score of $total. Logs at $out."
