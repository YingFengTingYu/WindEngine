#requires -Version 7.3
[CmdletBinding()]
param(
    [string] $Port = $env:OPENORBIS_SDK,
    [string] $Emulator = $env:SHADPS4,
    [string] $Output = "$PSScriptRoot/../../artifacts/gnm/$(Get-Date -Format yyyyMMdd-HHmmss-fff)",
    [switch] $NegativeControl
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (!$Port) { throw 'Activate the OpenOrbis SDK before running the test.' }
$runner = if (Test-Path -LiteralPath "$Port/run-shadps4.ps1") { "$Port/run-shadps4.ps1" }
          else { "$Port/eng/run-shadps4.ps1" }
$runner = (Resolve-Path -LiteralPath $runner).Path
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if (Test-Path -LiteralPath $Output) { throw "Choose a new test output directory: $Output" }
$logs = [IO.Directory]::CreateDirectory("$Output/logs").FullName
$run = @{ TimeoutSeconds = 45 }
if ($Emulator) { $run.Emulator = $Emulator }

function Save-GnmRun([string] $Name, [int] $ExpectedSamples, [string] $Capture) {
    $root = "$Output/$Name"
    $samples = @(Select-String -LiteralPath "$root/guest.log" -Pattern 'expected=([0-9a-f]{8}) actual=([0-9a-f]{8})')
    if ($samples.Count -ne $ExpectedSamples) { throw "$Name sample count mismatch." }
    $exact = @($samples | Where-Object { $_.Matches[0].Groups[1].Value -eq $_.Matches[0].Groups[2].Value })
    $raw = Get-Item -LiteralPath "$root/user/data/$Capture"
    if ($raw.Length -ne 1280 * 720 * 4) { throw "$Name back buffer is incomplete." }
    Copy-Item -LiteralPath "$root/result.json" -Destination "$logs/$Name.json"
    Copy-Item -LiteralPath "$root/guest.log" -Destination "$logs/$Name.log"
    Get-Content -LiteralPath "$root/user/log/shad_log.txt" |
        Where-Object { $_ -match 'GPU_(Model|Vulkan_Driver|Vulkan_Version):|RegisterBuffers: startIndex|Compiling (fs|vs) shader|Compiling graphics pipeline|process\.cpp:\d+ exit:|Exiting with status code' } |
        Set-Content -LiteralPath "$logs/$Name-renderer.log"
    return [ordered]@{
        samples = $samples.Count
        exact = $exact.Count
        rgba8Sha256 = (Get-FileHash -LiteralPath $raw.FullName).Hash.ToLowerInvariant()
    }
}

# Run a separate, pure C executable against the same native graphics code first.
& "$PSScriptRoot/Control/build.ps1" -Out "$Output/control-build"
$control = "$Output/control-build/eboot.bin"
& $runner @run -Eboot $control -Output "$Output/control" -Readback -Expect 'GNM PASS 61 samples 3 flips'
Copy-Item -LiteralPath "$Output/control-build/readelf.txt" -Destination "$logs/control-readelf.txt"
$native = Save-GnmRun control 61 'gnm-backbuffer.rgba'
if ($NegativeControl) {
    & $runner @run -Eboot $control -Output "$Output/disabled" -ExpectedExitCode 2 -Expect 'GNM FAIL pixel mismatches='
    $positive = Get-Content -Raw "$Output/control/result.json" | ConvertFrom-Json
    $negative = Get-Content -Raw "$Output/disabled/result.json" | ConvertFrom-Json
    if ($positive.imageSha256 -ne $negative.imageSha256) { throw 'Control binary changed between runs.' }
    Copy-Item -LiteralPath "$Output/disabled/guest.log" -Destination "$logs/readback-off.log"
    Copy-Item -LiteralPath "$Output/disabled/result.json" -Destination "$logs/readback-off.json"
}

# The repository's NuGet.Config declares this local feed, which may be empty on a fresh clone.
[void][IO.Directory]::CreateDirectory("$PSScriptRoot/../../artifacts/packages")
# Only dotnet publish builds, audits and links the C# executable.
dotnet publish "$PSScriptRoot/OpenOrbisGnm.csproj" -p:OpenOrbisFormat=Eboot -c Release -o "$Output/publish" "-p:ArtifactsPath=$Output/build" |
    Tee-Object -FilePath "$Output/publish.log"
& $runner @run -Eboot "$Output/publish/eboot.bin" -Output "$Output/managed" -Readback -Expect 'GNM managed PASS samples=72 flips=3'
$managed = Save-GnmRun managed 72 'gnm-managed.rgba'
$objects = "$Output/build/obj/OpenOrbisGnm/release/openorbis"
Copy-Item "$objects/audit.log" "$logs/managed-audit.log"
Copy-Item "$objects/bindings.json" "$logs/managed-bindings.json"
$raw = "$Output/managed/user/data/gnm-managed.rgba"
& "$PSScriptRoot/convert-readback.ps1" -InputFile $raw -OutputFile "$logs/frame.png"
[ordered]@{
    native = $native
    managed = $managed
    sameFrame = $native.rgba8Sha256 -eq $managed.rgba8Sha256
    pngSha256 = (Get-FileHash -LiteralPath "$logs/frame.png").Hash.ToLowerInvariant()
    clang = (& clang --version | Select-Object -First 1)
    dotnet = (dotnet --version)
} | ConvertTo-Json | Set-Content -LiteralPath "$logs/comparison.json"
if ($native.rgba8Sha256 -ne $managed.rgba8Sha256) {
    throw "Final frame mismatch. Compare both captures and the sample logs in $Output."
}
Write-Host "GNM frame comparison passed. Logs: $logs"
