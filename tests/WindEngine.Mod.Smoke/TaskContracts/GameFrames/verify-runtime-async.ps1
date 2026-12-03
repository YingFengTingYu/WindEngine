[CmdletBinding()]
param(
    [string] $Player,
    [string] $ModPackageVersion,
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

if (!$OutputDirectory) {
    $repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../..'))
    $OutputDirectory = Join-Path $repo 'artifacts/mod-target-frameworks/gameframes-runtime-async'
}
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$package = @()
if ($ModPackageVersion) {
    $package = @("-p:ModPackageVersion=$ModPackageVersion")
}
if (!$Player) {
    $hostBuild = Join-Path $output 'host'
    & dotnet build "$PSScriptRoot/GameFrames.csproj" -c Release --artifacts-path $hostBuild --nologo -v:q @package *> "$output/host-build.log"
    if ($LASTEXITCODE -ne 0) { throw "GameFrames build failed. See $output/host-build.log." }
    $Player = Join-Path $hostBuild 'bin/GameFrames/release/GameFrames.dll'
}
$playerPath = (Resolve-Path -LiteralPath $Player).Path

function Assert-RuntimeAsyncMethods([string] $Assembly, [bool] $Enabled) {
    $stream = [IO.File]::OpenRead($Assembly)
    $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
    try {
        $metadata = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        $runtimeAsyncMethods = foreach ($handle in $metadata.MethodDefinitions) {
            $method = $metadata.GetMethodDefinition($handle)
            if ($method.ImplAttributes -band 0x2000) { # MethodImplAttributes.Async
                $metadata.GetString($method.Name)
            }
        }
        foreach ($name in 'AwardWhenReady', 'AwardQuestWhenReady') {
            if (($runtimeAsyncMethods -contains $name) -ne $Enabled) {
                throw "Unexpected runtime-async metadata for $name in $Assembly."
            }
        }
    } finally {
        $pe.Dispose()
    }
}

$stage = [IO.Directory]::CreateTempSubdirectory('windengine-gameframes-')
try {
    Get-ChildItem -LiteralPath (Split-Path -LiteralPath $playerPath) -Force |
        Copy-Item -Destination $stage.FullName -Recurse -Force
    $stagedPlayer = Join-Path $stage.FullName ([IO.Path]::GetFileName($playerPath))
    $mods = [IO.Directory]::CreateDirectory((Join-Path $stage.FullName 'mods')).FullName
    foreach ($mode in 'off', 'on') {
        $run = [IO.Directory]::CreateDirectory((Join-Path $output $mode)).FullName
        $sdk = Join-Path $run 'sdk'
        & dotnet build "$PSScriptRoot/Guest/FrameGuest.csproj" -c Release --artifacts-path $sdk --nologo -v:q @package "-p:FrameGuestRuntimeAsync=$mode" *> "$run/build.log"
        if ($LASTEXITCODE -ne 0) { throw "FrameGuest build failed for runtime-async=$mode. See $run/build.log." }

        $guestBuild = Join-Path $sdk 'bin/FrameGuest/release'
        $dll = Join-Path $guestBuild 'FrameGuest.dll'
        $pdb = Join-Path $guestBuild 'FrameGuest.pdb'
        Assert-RuntimeAsyncMethods $dll ($mode -eq 'on')
        Copy-Item -LiteralPath $dll, $pdb -Destination $mods -Force

        $playerLog = Join-Path $run 'player.log'
        if ([IO.Path]::GetExtension($stagedPlayer) -eq '.dll') {
            & dotnet $stagedPlayer *> $playerLog
        } else {
            & $stagedPlayer *> $playerLog
        }
        $exitCode = $LASTEXITCODE
        $lines = Get-Content -LiteralPath $playerLog
        if ($exitCode -ne 0 -or
            $lines -notcontains 'PASS cross-frame mod awaits, debug source locations, reload rollback and session isolation.' -or
            $lines -notcontains 'PASS quest cancellation on entity removal, late completion, and mod reload across 9 game frames.') {
            throw "GameFrames failed for runtime-async=$mode (exit code $exitCode). See $playerLog."
        }
        Write-Output "PASS net11.0 FrameGuest runtime-async=$mode across 22 game frames."
    }
} finally {
    if ($stage.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath())) {
        Remove-Item -LiteralPath $stage.FullName -Recurse -Force
    }
}
