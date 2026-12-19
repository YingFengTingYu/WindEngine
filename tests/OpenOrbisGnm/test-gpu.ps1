#requires -Version 7.3
[CmdletBinding()]
param(
    [string] $Port = $env:OPENORBIS_SDK,
    [string] $Emulator = $env:SHADPS4,
    [string] $Output = "$PSScriptRoot/../../artifacts/gnm-gpu/$(Get-Date -Format yyyyMMdd-HHmmss-fff)",
    [ValidateSet('Scene', 'Skin', 'Compute', 'Targets')][string[]] $Test = @('Scene', 'Skin', 'Compute', 'Targets'),
    [string] $PackageVersion,
    [switch] $SkinNegativeControl
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (!$Port) { throw 'Supply -Port with the standalone OpenOrbis SDK for the native probes and runner.' }
$Port = (Resolve-Path -LiteralPath $Port).Path
$runner = if (Test-Path -LiteralPath "$Port/run-shadps4.ps1") { "$Port/run-shadps4.ps1" }
          else { "$Port/eng/run-shadps4.ps1" }
if (!$Emulator -and (Test-Path -LiteralPath "$Port/openorbis.json")) {
    $Emulator = (Get-Content -LiteralPath "$Port/openorbis.json" -Raw | ConvertFrom-Json).emulator
}
$run = @{ Readback = $true; TimeoutSeconds = 60 }
if ($Emulator) { $run.Emulator = (Resolve-Path -LiteralPath $Emulator).Path }
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if (Test-Path -LiteralPath $Output) { throw "Choose a new output directory: $Output" }
$root = (Resolve-Path -LiteralPath "$PSScriptRoot/../..").Path
if (!$env:OO_PS4_TOOLCHAIN -and (Test-Path -LiteralPath "$Port/activate.ps1")) {
    . "$Port/activate.ps1"
}

function Read-Guest([string]$Path) {
    Get-Content -LiteralPath "$Path/guest.log" | ForEach-Object {
        if ($_ -match '\[stdout\] (.+)$') { $Matches[1] }
    }
}

foreach ($case in $Test) {
    $name = "OpenOrbisGnm$case"
    $source = "$root/tests/$name"
    $folder = "$Output/$case"
    $logs = [IO.Directory]::CreateDirectory("$folder/logs").FullName
    $pass = "GNM $($case.ToLowerInvariant()) PASS"
    & "$root/tests/OpenOrbisGnmBc/Control/build.ps1" -Probe "$source/Control/probe.c" -Out "$folder/control"
    & $runner @run -Eboot "$folder/control/eboot.bin" -Output "$folder/native" -Expect $pass
    Copy-Item -LiteralPath "$folder/control/readelf.txt" -Destination $logs

    $options = @('-c', 'Release', '-m:2', "-p:ArtifactsPath=$Output/build", '-o', "$folder/app")
    if ($PackageVersion) { $options += "-p:WindGnmPackageVersion=$PackageVersion" }
    dotnet publish "$source/$name.csproj" @options | Tee-Object -FilePath "$folder/publish.log"
    $obj = "$Output/build/obj/$name"
    if ($PackageVersion) {
        $id = 'WindEngine.Graphics.Gnm'
        $local = "$root/artifacts/packages/$id.$PackageVersion.nupkg"
        $hash = [Convert]::FromHexString((Get-FileHash -LiteralPath $local -Algorithm SHA512).Hash)
        $assets = Get-Content -LiteralPath "$obj/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
        if ($assets.libraries["$id/$PackageVersion"].sha512 -cne [Convert]::ToBase64String($hash)) {
            throw "The $id package does not match the local feed. Use a new version."
        }
    }
    $audit = "$obj/release/openorbis/audit.log"
    if (!(Select-String -LiteralPath $audit -SimpleMatch 'PASS OpenOrbis ELF, SELF and static Jaguar ISA checks')) {
        throw "Missing OpenOrbis ELF/SELF/ISA audit for $case."
    }
    Copy-Item -LiteralPath $audit -Destination $logs
    & $runner @run -Eboot "$folder/app/$name.pkg" -Output "$folder/managed" -Expect $pass
    foreach ($variant in 'native','managed') {
        Copy-Item -LiteralPath "$folder/$variant/result.json" -Destination "$logs/$variant.json"
        Read-Guest "$folder/$variant" | Set-Content -LiteralPath "$logs/$variant.log"
        $result = Get-Content -LiteralPath "$logs/$variant.json" -Raw | ConvertFrom-Json
        if (!$result.passed -or !$result.readback -or $result.guestExitCode -ne 0) {
            throw "$case $variant did not finish with readback and guest exit 0."
        }
    }
    $native = @(Get-Content -LiteralPath "$logs/native.log")
    $managed = @(Get-Content -LiteralPath "$logs/managed.log")
    if ($case -eq 'Scene') {
        if ($native.Count -lt 18 -or (Compare-Object $native $managed -CaseSensitive -SyncWindow 0)) {
            throw 'Native and C# scene coverage, resolve or depth results differ.'
        }
    } elseif ($case -eq 'Skin') {
        if ($native.Count -ne 5 -or (Compare-Object $native $managed -CaseSensitive -SyncWindow 0)) {
            throw 'Native and C# skinning or instance checks differ.'
        }
        foreach ($samples in 1,4) {
            if (!($native -match "^GNM skin ${samples}x joints=256 draws=32 covered=5376 .* errors=0$") -or
                !($native -match "^GNM instances ${samples}x green=24672 last=ff00ff00 reset=ff0000(80|7f) errors=0$")) {
                throw "Missing ${samples}x palette, instance addressing or reset checks."
            }
        }
        # The 64-bit OrbShdr identifier precedes the trailing CRC. Check both
        # vertex programs really reached the emulator's GPU compiler.
        $header = Get-Content -LiteralPath "$root/src/graphics/WindEngine.Graphics.Gnm/Native/Shaders/sprite.h" -Raw
        foreach ($variant in 'native','managed') {
            $gpu = Get-Content -LiteralPath "$folder/$variant/user/log/shad_log.txt" |
                Where-Object { $_ -match 'GPU_(Model|Vulkan_Driver):|Compiling vs shader' } |
                ForEach-Object { $_.TrimEnd() }
            $gpu | Set-Content -LiteralPath "$logs/$variant-gpu.txt"
            foreach ($shader in 'skinned_vs','instanced_vs') {
                $block = [regex]::Match($header, "(?s)uint32_t $shader\[\] = \{(.*?)\};")
                $words = [regex]::Matches($block.Groups[1].Value, '0x([a-f0-9]{8})u')
                if ($words.Count -lt 7) { throw "Missing shader footer for $shader" }
                $id = $words[-2].Groups[1].Value + $words[-3].Groups[1].Value
                if (!($gpu -match "Compiling vs shader 0x0*$($id.TrimStart('0'))\b")) {
                    throw "$variant did not compile $shader ($id)."
                }
            }
            if ($SkinNegativeControl) {
                $image = if ($variant -eq 'native') { "$folder/control/eboot.bin" } else { "$folder/app/$name.pkg" }
                $disabled = "$folder/$variant-disabled"
                & $runner @run -Readback:$false -Eboot $image -Output $disabled -ExpectedExitCode 1 -Expect 'GNM skin FAIL'
                $positive = Get-Content -LiteralPath "$logs/$variant.json" -Raw | ConvertFrom-Json
                $negative = Get-Content -LiteralPath "$disabled/result.json" -Raw | ConvertFrom-Json
                if ($negative.readback -or $negative.imageSha256 -ne $positive.imageSha256 -or
                    $negative.packageSha256 -ne $positive.packageSha256) {
                    throw "Expected the same $variant binary with readback disabled."
                }
                Copy-Item -LiteralPath "$disabled/result.json" -Destination "$logs/$variant-disabled.json"
                Read-Guest $disabled | Set-Content -LiteralPath "$logs/$variant-disabled.txt"
            }
        }
    } elseif ($case -eq 'Targets') {
        $colors = 'GNM targets primary=ff000000/ff00ff00 secondary=ff00ff00/ff000000'
        if ($native -notcontains $colors -or $managed -notcontains $colors -or
            $managed -notcontains 'GNM targets clear, feedback rejection and unbind passed') {
            throw 'Missing dual attachment or feedback checks.'
        }
    } elseif ($case -eq 'Compute') {
        if (!($native -match '^GNM compute buffers first=4 last=516 guard=130$') -or
            !($native -match '^GNM compute pixels left=ff0000ff right=ff00ff00$') -or
            !($managed -match '^Compute readback and same-frame draw passed') -or
            @($managed -match '^GNM Contours t=.* pixels=5723 .* outside=0$').Count -ne 2) {
            throw 'Missing compute buffer, image or Contours checks.'
        }
    }
    $summary = [ordered]@{ test = $case; packageVersion = $PackageVersion; hardwareVerified = $false }
    if ($PackageVersion) { $summary.packageSha256 = (Get-FileHash -LiteralPath $local).Hash.ToLowerInvariant() }
    if ($case -eq 'Skin') {
        $summary.pixelsPerProgram = 2 * (128 * 64 + 272 * 256)
        $summary.negativeControl = [bool]$SkinNegativeControl
    }
    $summary | ConvertTo-Json | Set-Content -LiteralPath "$logs/summary.json"
    Write-Host "$case passed. Logs: $logs"
}
