#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Player,
    [Parameter(Mandatory)] [ValidateSet('x86', 'x64')] [string] $Architecture,
    [Parameter(Mandatory)] [string] $ReferenceDirectory,
    [Parameter(Mandatory)] [string] $HistoricalReplayDirectory,
    [Parameter(Mandatory)] [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$playerPath = (Resolve-Path -LiteralPath $Player).Path
$reference = (Resolve-Path -LiteralPath $ReferenceDirectory).Path
$historical = (Resolve-Path -LiteralPath $HistoricalReplayDirectory).Path
$expected = Get-Content -Raw -LiteralPath "$reference/results.json" | ConvertFrom-Json

$pe = [System.Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($playerPath))
try {
    $headers = $pe.PEHeaders
    $machine = '{0:X4}' -f [uint16]$headers.CoffHeader.Machine
    $cliRva = $headers.PEHeader.CorHeaderTableDirectory.RelativeVirtualAddress
    $expectedMachine = @{ x86 = '014C'; x64 = '8664' }[$Architecture]
    if ($machine -ne $expectedMachine -or $cliRva -ne 0 -or $headers.CorHeader) {
        throw "Expected a native $Architecture PE. Found machine $machine and CLI header RVA $cliRva."
    }
} finally {
    $pe.Dispose()
}

$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$logNames = 'results.json', 'frame-modes', 'contracts-native.log', 'frameworks.log', 'ordinal.log', 'old-tasks.log'
foreach ($name in $logNames) {
    if (Test-Path -LiteralPath (Join-Path $output $name)) {
        throw "Replay output already exists at $output/$name. Use a fresh output directory."
    }
}

function Invoke-Replay($Log, [string[]] $Arguments, [string[]] $ExpectedLines) {
    & $stagedPlayer @Arguments *> $Log
    $code = $LASTEXITCODE
    $lines = @(Get-Content -LiteralPath $Log | Where-Object { $_ -like 'PASS *' })
    $missing = @($ExpectedLines | Where-Object { $lines -notcontains $_ })
    [ordered]@{ exitCode = $code; passed = $code -eq 0 -and $missing.Count -eq 0; results = $lines; missing = $missing }
}

function Get-FixtureHashes([string] $Directory) {
    $hashes = [ordered]@{}
    foreach ($file in Get-ChildItem -LiteralPath $Directory -File -Recurse | Sort-Object FullName) {
        $relative = [IO.Path]::GetRelativePath($Directory, $file.FullName).Replace('\', '/')
        $hashes[$relative] = (Get-FileHash -LiteralPath $file.FullName).Hash
    }
    $hashes
}

$contracts = Join-Path $reference 'contracts/replay'
$frameworks = Join-Path $reference 'target-frameworks/replay'
$ordinal = Join-Path $reference 'target-frameworks/bcl-replay'
$contractHash = (Get-FileHash -LiteralPath "$contracts/RuntimeAsyncGuest.dll").Hash
if ($contractHash -ne $expected.contractGuestSha256) {
    throw 'RuntimeAsyncGuest.dll differs from the recorded reference replay.'
}

$stage = [IO.Directory]::CreateTempSubdirectory('windengine-native-replay-')
try {
    Get-ChildItem -LiteralPath (Split-Path -LiteralPath $playerPath) -Force |
        Copy-Item -Destination $stage.FullName -Recurse -Force
    $stagedPlayer = Join-Path $stage.FullName ([IO.Path]::GetFileName($playerPath))
    $playerHash = (Get-FileHash -LiteralPath $stagedPlayer).Hash
    $mods = [IO.Directory]::CreateDirectory((Join-Path $stage.FullName 'mods')).FullName
    $frames = foreach ($mode in 'off', 'on') {
        $frame = $expected.frames | Where-Object compilerMode -eq $mode
        $guestBuild = Join-Path $reference "frame-modes/$mode/sdk/bin/FrameGuest/release"
        Copy-Item -LiteralPath "$guestBuild/FrameGuest.dll", "$guestBuild/FrameGuest.pdb" -Destination $mods -Force
        $guestHash = (Get-FileHash -LiteralPath "$mods/FrameGuest.dll").Hash
        $pdbHash = (Get-FileHash -LiteralPath "$mods/FrameGuest.pdb").Hash
        if ($guestHash -ne $frame.guestSha256 -or $pdbHash -ne $frame.pdbSha256) {
            throw "Staged FrameGuest DLL or PDB differs from the reference runtime-async=$mode run."
        }
        $run = [IO.Directory]::CreateDirectory((Join-Path $output "frame-modes/$mode")).FullName
        $result = Invoke-Replay "$run/player.log" @() $frame.results
        [ordered]@{ compilerMode = $mode; guestSha256 = $guestHash; pdbSha256 = $pdbHash; replay = $result }
    }

    $report = [ordered]@{
        package = $expected.package
        architecture = $Architecture
        arch = $machine
        cliHeaderRva = $cliRva
        playerSha256 = $playerHash
        frames = @($frames)
        contractGuestSha256 = $contractHash
        contracts = Invoke-Replay "$output/contracts-native.log" @('--runtime-async-contracts', $contracts) @($expected.contracts[0])
        frameworks = Invoke-Replay "$output/frameworks.log" @('--replay', $frameworks) $expected.frameworks
        ordinal = Invoke-Replay "$output/ordinal.log" @('--replay', $ordinal) $expected.ordinal
        priorTasks = Invoke-Replay "$output/old-tasks.log" @('--replay', $historical) $expected.priorTasks
        fixtureSha256 = [ordered]@{
            contracts = Get-FixtureHashes $contracts
            frameworks = Get-FixtureHashes $frameworks
            ordinal = Get-FixtureHashes $ordinal
            priorTasks = Get-FixtureHashes $historical
        }
    }
    if (!($report.contracts.results -match '^PASS VM depth limit, same-session recovery, and 200 inline continuations \((completed|reached the VM depth limit)\)\.$')) {
        $report.contracts.passed = $false
        $report.contracts.missing += 'VM depth limit, same-session recovery, and 200 inline continuations'
    }
    $report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath "$output/results.json"
    $checks = @($frames | ForEach-Object { $_.replay }) + @($report.contracts, $report.frameworks, $report.ordinal, $report.priorTasks)
    if ($checks | Where-Object { !$_.passed }) {
        throw "Replay failed. See $output/results.json and the player logs."
    }
    if ((Get-FileHash -LiteralPath $playerPath).Hash -ne $playerHash) {
        throw "The published player changed during replay: $playerPath."
    }
    Write-Output "PASS Windows $Architecture native replay. Results at $output/results.json."
} finally {
    if ($stage.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath())) {
        Remove-Item -LiteralPath $stage.FullName -Recurse -Force
    }
}
