param([string]$UnityEditor, [switch]$Verify)
$ErrorActionPreference = 'Stop'
$project = $PSScriptRoot
$repo = (Resolve-Path "$project/../..").Path
if (!$UnityEditor) {
    $version = ((Get-Content "$project/ProjectSettings/ProjectVersion.txt" -TotalCount 1) -split ': ')[1]
    $UnityEditor = Join-Path $env:ProgramFiles "Unity/Hub/Editor/$version/Editor/Unity.exe"
}
$editor = (Resolve-Path -LiteralPath $UnityEditor).Path
$artifacts = Join-Path $repo 'artifacts'
$null = New-Item -ItemType Directory -Force -Path $artifacts
& "$repo/build/prepare-unity.ps1" -UnityProject $project
$buildLog = Join-Path $artifacts 'unity-win-build.log'
$build = Start-Process $editor -ArgumentList @('-batchmode','-quit','-projectPath',('"' + $project + '"'),
    '-executeMethod','HelloBuild.Windows','-logFile',('"' + $buildLog + '"')) -WindowStyle Hidden -Wait -PassThru
if ($build.ExitCode) { throw "Unity build failed ($($build.ExitCode)). See $buildLog" }
Select-String -LiteralPath $buildLog -Pattern '^Missing Unity shader for WindFX ' | ForEach-Object { Write-Warning $_.Line }
$player = if ($env:WIND_UNITY_PLAYER) { $env:WIND_UNITY_PLAYER } else { Join-Path $artifacts 'unity-player/Hello.exe' }
if ($Verify) {
    $playerLog = Join-Path $artifacts 'unity-win-smoke.log'
    $run = Start-Process $player -ArgumentList @('-screen-fullscreen','0','-screen-width','960','-screen-height','540',
        '-windSmoke','-logFile',('"' + $playerLog + '"')) -WindowStyle Hidden -PassThru
    if (!$run.WaitForExit(120000)) {
        $run.Kill()
        throw "WindEngine sample timed out. See $playerLog"
    }
    if ($run.ExitCode -ne 0 -or !(Select-String -LiteralPath $playerLog -SimpleMatch 'PASS WindEngine Unity Windows Player' -Quiet)) {
        throw "WindEngine Player validation failed. See $playerLog"
    }
}
Write-Output $player
