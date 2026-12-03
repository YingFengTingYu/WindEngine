param([string]$Filter = '', [string]$OutputDirectory, [string]$StageDirectory, [string]$Version, [switch]$VerifyManaged,
    [switch]$SkipNkgBuild, [switch]$Check, [switch]$ExtendedWorkloadBudget)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
$root = Join-Path $repo 'artifacts/coreclr-contracts'
$source = Join-Path $root 'source/src/tests/managed-net10'
$revision = '9a8ce810b75da72cc0c0e55c2c21480f9287c64c'
function Build-Upstream([string[]]$Suites) {
    # All runners consume the same PE bytes, including the desktop comparison. Serialize concurrent
    # native-host staging so MSBuild cannot write a shared obj or canonical DLL simultaneously.
    $key = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($root)))
    $writer = [Threading.Mutex]::new($false, "WindEngine.CoreClrContracts.$key")
    try {
        try { $null = $writer.WaitOne() } catch [Threading.AbandonedMutexException] { }
        try {
            foreach ($suite in $Suites) {
                $name = "ManagedNet10.$suite"
                dotnet build (Join-Path $source "$name/$name.csproj") -c Release -o (Join-Path $root $suite) --nologo -v:q
                if ($LASTEXITCODE) { throw "Upstream build failed: $suite" }
            }
            if (!$SkipNkgBuild) { & (Join-Path $PSScriptRoot 'prepare-nkg.ps1') -Root $root }
        } finally { $writer.ReleaseMutex() }
    } finally { $writer.Dispose() }
}
if (!$OutputDirectory) { $OutputDirectory = if ($Filter) { Join-Path $root ('filtered-' + ($Filter -replace '[^\w.-]', '_')) } else { $root } }
foreach ($line in Get-Content (Join-Path $PSScriptRoot 'sources.sha256')) {
    $hash, $name = $line -split ' ', 2
    $file = Join-Path $source $name
    if (!(Test-Path $file)) {
        $null = New-Item -ItemType Directory -Force (Split-Path $file)
        $temporary = "$file.$PID.tmp"
        Invoke-WebRequest "https://raw.githubusercontent.com/focus-creative-games/leanclr/$revision/src/tests/managed-net10/$name" -OutFile $temporary
        if ((Get-FileHash $temporary).Hash -ne $hash) { throw "Unexpected upstream download: $name" }
        [IO.File]::Move($temporary, $file, $true)
    }
    if ((Get-FileHash $file).Hash -ne $hash) { throw "Unexpected upstream source hash: $name" }
}
if ($StageDirectory) {
    $stage = (New-Item -ItemType Directory -Force $StageDirectory).FullName
    $work = Join-Path $root "native-staging/$PID"
    $license = Join-Path $root 'LICENSE'
    $licenseHash = '26EC483CAB9CA08B8F62534ADC7B24DB881880BE8D84A794F5E77C764420CED7'
    if (!(Test-Path -LiteralPath $license)) {
        Invoke-WebRequest "https://raw.githubusercontent.com/focus-creative-games/leanclr/$revision/LICENSE" -OutFile "$license.$PID.tmp"
        if ((Get-FileHash "$license.$PID.tmp").Hash -ne $licenseHash) { throw 'Unexpected upstream license download.' }
        [IO.File]::Move("$license.$PID.tmp", $license, $true)
    }
    if ((Get-FileHash $license).Hash -ne $licenseHash) { throw 'Unexpected upstream license hash.' }
    Copy-Item -LiteralPath $license -Destination (Join-Path $stage 'LeanCLR-LICENSE.txt')
    Build-Upstream @('GcContracts', 'Smoke', 'NkgSmoke')
    $odinRepo = Join-Path $root 'nkg-sync/externals/odin-serializer'
    if ((git -C $odinRepo rev-parse HEAD) -ne '3fcb31b9f75247404967c829c905dd8784d678db') { throw 'Unexpected Odin source revision.' }
    Copy-Item -LiteralPath (Join-Path $odinRepo 'LICENSE') -Destination (Join-Path $stage 'Odin-LICENSE.txt')
    $uniTaskLicense = Join-Path $root 'UniTask-LICENSE.txt'
    if (!(Test-Path -LiteralPath $uniTaskLicense)) {
        Invoke-WebRequest 'https://raw.githubusercontent.com/Cysharp/UniTask/2e993ff18f28c931602a07292df0b0804eebef99/LICENSE' -OutFile "$uniTaskLicense.$PID.tmp"
        [IO.File]::Move("$uniTaskLicense.$PID.tmp", $uniTaskLicense, $true)
    }
    if ((Get-FileHash $uniTaskLicense).Hash -ne 'B0E6AADA5CDFF8E90865B150498B81AF955343F1D8F091E5B609FD94C4D4B3D0') { throw 'Unexpected UniTask license hash.' }
    Copy-Item -LiteralPath $uniTaskLicense -Destination (Join-Path $stage 'UniTask-LICENSE.txt')
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'workload-notices.txt') -Destination $stage
    $runner = Join-Path $work 'runner'
    $build = @('build', (Join-Path $PSScriptRoot 'CoreClrContracts.csproj'), '-c', 'Release', '--artifacts-path', (Join-Path $work 'sdk'), '-o', $runner, '-v:q')
    if ($Version) { $build += "-p:Version=$Version" }
    dotnet @build
    if ($LASTEXITCODE) { throw 'Could not build the .NET 10 adapter writer.' }
    $replay = @((Join-Path $runner 'CoreClrContracts.dll'), $root, '--stage-native', $stage)
    if ($VerifyManaged) { $replay += '--verify-managed' }
    dotnet @replay
    if ($LASTEXITCODE) { throw '.NET 10 contract staging or replay failed.' }
    return
}
Build-Upstream @('ApiContracts','GcContracts','Smoke','GlobalizationContracts','NkgSmoke','EngineContracts')
dotnet build (Join-Path $PSScriptRoot 'LegacySpan/LegacySpan.csproj') -c Release -o (Join-Path $root 'LegacySpan') --nologo -v:q
if ($LASTEXITCODE) { throw 'Upstream legacy span regression failed to build.' }
$runnerArgs = @($root, '--output', $OutputDirectory)
if ($ExtendedWorkloadBudget) { $runnerArgs += '--extended-workload-budget' }
if ($Filter) { $runnerArgs += @('--filter', $Filter) }
if ($Check) { $runnerArgs += @('--check', (Join-Path $PSScriptRoot 'baseline.json')) }
dotnet run --project $PSScriptRoot -c Release -- @runnerArgs
if ($LASTEXITCODE) { throw 'CoreCLR branch comparison failed to run.' }
Write-Host (Join-Path $OutputDirectory 'cases.jsonl')
