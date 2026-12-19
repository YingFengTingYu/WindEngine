#requires -Version 7.3
param(
    [Parameter(Mandatory)][string]$EdenCli,
    [string]$Output = "$PSScriptRoot/../../artifacts/switch-output/$(Get-Date -Format yyyyMMdd-HHmmssfff)",
    [ValidateRange(1, 600)][int]$TimeoutSeconds = 90,
    [string]$PackageVersion
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$exe = Get-Item -LiteralPath $EdenCli
if (Test-Path -LiteralPath $Output) { throw "Choose a new output directory for the test: $Output" }
$Output = (New-Item -ItemType Directory -Path $Output -Force).FullName
$work = (New-Item -ItemType Directory -Path "$Output/work").FullName
$summary = "$Output/results.log"
$controls = @{}

function Test-SwitchOutput([string]$Case, [string]$Image, [string]$Expected) {
    # Eden uses the user directory beside the executable as a portable profile.
    $run = "$work/$Case"
    foreach ($dir in 'config','log','nand','sdmc','load','dump','tas','screenshots','shader') {
        New-Item -ItemType Directory -Force "$run/user/$dir" | Out-Null
    }
    Copy-Item -LiteralPath $exe.FullName -Destination "$run/eden-cli.exe"
    foreach ($license in 'LICENSE.txt','LICENSES') {
        $file = Join-Path $exe.DirectoryName $license
        if (Test-Path -LiteralPath $file) { Copy-Item -LiteralPath $file -Destination $run -Recurse }
    }
    $Case | Set-Content -LiteralPath "$run/user/sdmc/wind-output-case.txt" -Encoding utf8NoBOM
    @"
[Core]
use_multi_core\default=false
use_multi_core=true
[Cpu]
cpu_accuracy\default=false
cpu_accuracy=1
[Renderer]
backend\default=false
backend=1
[Debugging]
log_filter\default=false
log_filter="*:Info"
[Miscellaneous]
flush_line\default=false
flush_line=true
"@ | Set-Content -LiteralPath "$run/user/config/sdl2-config.ini" -Encoding utf8NoBOM
    $log = "$run/user/log/eden_log.txt"
    $process = Start-Process "$run/eden-cli.exe" -WorkingDirectory $run -WindowStyle Hidden -PassThru -ArgumentList @('-g',('"{0}"' -f $Image)) -RedirectStandardOutput "$run/out.log" -RedirectStandardError "$run/err.log"
    try {
        if (!$process.WaitForExit(1000 * $TimeoutSeconds)) {
            throw "Timeout running $Case after $TimeoutSeconds seconds."
        }
        $exitCode = $process.ExitCode
    } finally {
        if (!$process.HasExited) {
            Stop-Process -InputObject $process
            $process.WaitForExit()
        }
        $process.Dispose()
    }
    $lines = Get-Content -LiteralPath $log
    "[$Case] Eden exit=$exitCode" | Tee-Object -FilePath $summary -Append
    $lines | Where-Object { $_ -match '\[WIND-OUTPUT\]|\[WIND-NX\] (egl|deko3d)\.ready|\[NATIVE-(DK|EGL)\]|Eden Version:' } |
        Tee-Object -FilePath $summary -Append
    $decodeDiagnostic = 'shader_recompiler/frontend/maxwell/decode\.cpp:49:operator\(\).*decode\.cpp: assert Invalid insn 0x[0-9a-f]{16}$'
    $decode = @($lines -match $decodeDiagnostic).Count
    $syncDiagnostic = 'syncpoint_manager\.cpp:(74|113):operator\(\).*syncpoint_manager\.cpp: assert false$'
    $sync = @($lines -match $syncDiagnostic).Count
    $critical = @($lines -match '<Critical>' -notmatch $syncDiagnostic -notmatch $decodeDiagnostic)
    $lines -match $decodeDiagnostic | ForEach-Object { $_ -replace '^.*assert Invalid insn ','' } |
        Group-Object | ForEach-Object { "Invalid insn $($_.Name) x$($_.Count)" } | Add-Content -LiteralPath $summary
    "Eden diagnostics: shader decode=$decode syncpoint=$sync other critical=$($critical.Count)" | Tee-Object -FilePath $summary -Append
    # Eden v0.2.1 emits these specific diagnostics on the native EGL tests.
    # Bound any tolerances by this invocation's controls and never allow them on Deko3D.
    $limitSync = $limitDecode = 0
    if ($Case -eq 'native-egl') { $limitSync = 3 }
    if ($Case -eq 'native-triangle') { $limitSync = $controls['native-egl'].Sync; $limitDecode = 16 }
    if ($Case -like 'OpenGL-*') {
        $limitSync = $controls['native-triangle'].Sync
        $limitDecode = $controls['native-triangle'].Decode
    }
    if ($exitCode -ne 0 -or $lines -cnotcontains $Expected -or $critical.Count -or
        $sync -gt $limitSync -or $decode -gt $limitDecode -or
        $lines -match 'Unhandled exception|FailFast|\[WIND-OUTPUT\] FAIL') {
        $lines | Select-Object -Last 60 | Add-Content -LiteralPath $summary
        throw "$Case did not complete successfully. See $summary"
    }
    $controls[$Case] = @{ Sync = $sync; Decode = $decode }
}

function Test-NativeControls([string]$SdkRoot) {
    $kit = (Resolve-Path -LiteralPath "$SdkRoot/devkitpro").Path
    $bin = "$kit/devkitA64/bin"
    $dk = (Resolve-Path "$PSScriptRoot/../../src/graphics/WindEngine.Graphics.Deko3d/Native").Path
    $flags = @('-O2', '-march=armv8-a+crc+crypto', '-mtune=cortex-a57', '-mtp=soft', '-ftls-model=local-exec',
        '-fPIE', '-ffunction-sections', '-fdata-sections', '-D__SWITCH__', "-I$kit/libnx/include",
        "-I$kit/portlibs/switch/include", "-I$dk", "-specs=$kit/libnx/switch.specs")
    $libraries = @("-L$kit/libnx/lib", "-L$kit/portlibs/switch/lib", '-Wl,--start-group', '-ldeko3d',
        '-lEGL', '-ldrm_nouveau', '-lglapi', '-lstdc++', '-lnx', '-lm', '-Wl,--end-group')
    $oldPath = $env:Path
    $oldKit = $env:DEVKITPRO
    try {
        $env:DEVKITPRO = $kit
        $env:Path = "$bin;$oldPath"
        foreach ($target in 'deko','egl','triangle') {
            $source = if ($target -eq 'deko') { 'deko.c' } else { 'egl.c' }
            $options = @()
            if ($target -eq 'triangle') { $options += '-DDRAW_TRIANGLE' }
            & "$bin/aarch64-none-elf-gcc.exe" @flags @options "$PSScriptRoot/Control/$source" @libraries -o "$work/$target.elf"
            & "$kit/tools/bin/elf2nro.exe" "$work/$target.elf" "$work/$target.nro"
            $expected = if ($target -eq 'deko') {
                '[NATIVE-DK] size=1920x1080 firstRow=ffff0000 lastRow=ff0000ff flip=1'
            } else { '[NATIVE-EGL] PASS' }
            Test-SwitchOutput "native-$target" "$work/$target.nro" $expected
        }
    } finally {
        $env:Path = $oldPath
        $env:DEVKITPRO = $oldKit
    }
}

try {
    $project = "$PSScriptRoot/SwitchOutput.csproj"
    $sdkRoot = (dotnet msbuild $project -nologo -getProperty:LibnxSdkRoot | Select-Object -Last 1).Trim()
    "dotnet=$(dotnet --version)" | Set-Content -LiteralPath $summary
    "libnx=$((Get-Item -LiteralPath $sdkRoot).Name)" | Add-Content -LiteralPath $summary
    "Eden SHA256=$((Get-FileHash -LiteralPath $exe.FullName).Hash)" | Add-Content -LiteralPath $summary
    Test-NativeControls $sdkRoot
    $options = @('-c','Release','--artifacts-path',"$work/build",'-o',"$work/nro")
    if ($PackageVersion) { $options += "-p:WindSwitchPackageVersion=$PackageVersion" }
    dotnet publish $project @options
    $nro = "$work/nro/SwitchOutput.nro"
    if ($PackageVersion) {
        $assets = Get-Content "$work/build/obj/SwitchOutput/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
        foreach ($id in 'WindEngine.Platforms.Switch.Homebrew','WindEngine.Graphics.Deko3d','WindEngine.Graphics.OpenGL','WindEngine') {
            $local = "$PSScriptRoot/../../artifacts/packages/$id.$PackageVersion.nupkg"
            $hash = [Convert]::FromHexString((Get-FileHash -LiteralPath $local -Algorithm SHA512).Hash)
            if ($assets.libraries["$id/$PackageVersion"].sha512 -cne [Convert]::ToBase64String($hash)) {
                throw "The restored $id does not match the local feed."
            }
        }
        "WindEngine=$PackageVersion" | Add-Content -LiteralPath $summary
    }
    "NRO SHA256=$((Get-FileHash -LiteralPath $nro).Hash)" | Add-Content -LiteralPath $summary
    foreach ($backend in 'Deko3d','OpenGL') {
        Test-SwitchOutput "$backend-720" $nro "[WIND-OUTPUT] PASS $backend-720 size=1280x720 frames=3 pixels=18"
        Test-SwitchOutput "$backend-1080" $nro "[WIND-OUTPUT] PASS $backend-1080 size=1920x1080 frames=3 pixels=18"
    }
} finally {
    # Retain the compact test log only. Never delete a caller's existing directory.
    $target = (Resolve-Path -LiteralPath $work).Path
    if ((Split-Path -Parent $target) -ne $Output -or (Split-Path -Leaf $target) -ne 'work') {
        throw "Unexpected test directory: $target"
    }
    # Windows may retain the last executable mapping briefly after WaitForExit.
    for ($attempt = 1; Test-Path -LiteralPath $target; $attempt++) {
        try { Remove-Item -LiteralPath $target -Recurse -Force }
        catch [System.UnauthorizedAccessException], [System.IO.IOException] {
            if ($attempt -ge 20) { throw }
            Start-Sleep -Milliseconds 250
        }
    }
}
Write-Host "All Switch output modes passed. See $summary"
