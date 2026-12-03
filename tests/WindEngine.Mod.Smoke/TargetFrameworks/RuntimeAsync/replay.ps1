param([string]$Player, [string]$ModPackageVersion, [string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../..'))
$published = Join-Path $repo 'artifacts/mod-game-tasks/native-x64'
if (!$Player) {
    $Player = Join-Path $published 'player/GameFrames.exe'
    if (!$ModPackageVersion) {
        $ModPackageVersion = (Get-Content -Raw (Join-Path $published 'result.json') | ConvertFrom-Json).package
    }
}
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-target-frameworks/async-comparison' }
$Player = (Resolve-Path -LiteralPath $Player).Path
$package = @()
if ($ModPackageVersion) { $package = @("-p:ModPackageVersion=$ModPackageVersion") }
$rows = foreach ($mode in 'off', 'on') {
    $dir = [IO.Directory]::CreateDirectory((Join-Path $OutputDirectory $mode)).FullName
    $sdk = Join-Path $dir 'sdk'
    dotnet build "$PSScriptRoot/RuntimeAsync.csproj" -c Release --artifacts-path $sdk @package "-p:Features=runtime-async=$mode" --nologo -v:q *> "$dir/build.log"
    if ($LASTEXITCODE) { throw "Could not build $mode. See $dir/build.log." }
    $dll = Join-Path $sdk 'bin/RuntimeAsync/release/RuntimeAsync.dll'
    $clr = @(dotnet $dll)
    if ($LASTEXITCODE -or ($clr -join '') -ne '17') { throw "Unexpected .NET 11 CLR result in mode $mode." }
    $guest = [IO.Directory]::CreateDirectory("$dir/data/award").FullName
    Copy-Item -LiteralPath $dll -Destination $guest
    [ordered]@{ Name='award'; Entry='RuntimeAsync.dll'; Hook='dependency-dispatch'; Files=@('RuntimeAsync.dll'); Results=@{'10'=[int]$clr[0]} } |
        ConvertTo-Json -Depth 4 -AsArray | Set-Content "$dir/data/clr.json"
    & $Player --replay "$dir/data" *> "$dir/player.log"
    $code = $LASTEXITCODE
    $log = Get-Content -Raw "$dir/player.log"
    $matched = $code -eq 0 -and $log.Contains('PASS award: 1 cases matched the CLR.')
    $unsupported = $code -ne 0 -and ($log.Contains('uses .NET runtime async') -or $log.Contains('AsyncHelpers::UnsafeAwaitAwaiter'))
    if (!$matched -and ($mode -eq 'off' -or !$unsupported)) { throw "Unexpected $mode player result. See $dir/player.log." }
    [ordered]@{ compilerRuntimeAsync=$mode; guestSha256=(Get-FileHash $dll).Hash; desktopResult=[int]$clr[0]; playerMatchesClr=$matched }
}
$report = Join-Path $OutputDirectory 'results.json'
[ordered]@{ playerSha256=(Get-FileHash $Player).Hash; cases=@($rows) } | ConvertTo-Json -Depth 4 | Set-Content $report
Get-Content $report
