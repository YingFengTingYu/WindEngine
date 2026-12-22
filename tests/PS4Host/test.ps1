#requires -Version 7.3
[CmdletBinding()]
param(
    [string]$Out = "$PSScriptRoot/../../artifacts/ps4host/$(Get-Date -Format yyyyMMdd-HHmmssfff)",
    [string]$Sdk = $env:OPENORBIS_SDK,
    [string]$Port = "$PSScriptRoot/../../../NativeAOT_OpenOrbis",
    [string]$PackageVersion,
    [ValidateRange(0,3000)][int]$StressSeconds = 0
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
. "$Sdk/activate.ps1"
. "$PSScriptRoot/input.ps1"
. "$PSScriptRoot/tone.ps1"
$Port = (Resolve-Path -LiteralPath $Port).Path
$runner = "$env:OPENORBIS_SDK/run-shadps4.ps1"
if (Test-Path -LiteralPath $Out) { throw "Use a fresh directory for independent emulator profiles: $Out" }
$Out = (New-Item -ItemType Directory -Force $Out).FullName
$tc = $env:OO_PS4_TOOLCHAIN
$lib = "$tc/lib"
$controls = [ordered]@{
    pad = '-lScePad','-lSceUserService'
    multi = '-lScePad','-lSceUserService'
    hid = '-lSceUserService','-lSceKeyboard','-lSceMouse'
    ime = '-lScePad','-lSceUserService','-lSceImeDialog'
    system = '-lSceSystemService'
    audio = '-lSceAudioOut'
    tone = '-lSceAudioOut'
    save = '-lSceUserService','-lSceSaveData'
}
foreach ($probe in $controls.Keys) {
    [string[]]$modules = $controls[$probe]
    $dest = (New-Item -ItemType Directory "$Out/$probe").FullName
    Push-Location $dest
    try {
        [string[]]$extra = if ($probe -eq 'ime') { '-fshort-wchar' } else { @() }
        clang --target=x86_64-ps4-elf -march=x86-64-v2 -fPIC -O2 -Wall -Wextra -Werror -std=c11 @extra -isysroot $tc -isystem "$tc/include" -I "$Port/eng/bindings" -c "$PSScriptRoot/Control/$probe.c" -o probe.o
        ld.lld -m elf_x86_64 -pie --script "$tc/link.x" --eh-frame-hdr -L $lib -o app.elf probe.o @modules -lc -lkernel "$lib/crt1.o" "$lib/crti.o" "$lib/crtn.o"
        & "$tc/bin/windows/create-fself.exe" "-in=app.elf" "-out=app.oelf" --eboot "./eboot.bin" --paid 0x3800000000000011
        llvm-readelf -h -l -d app.elf | Set-Content readelf.txt
    } finally { Pop-Location }
    $image = "$dest/eboot.bin"
    $logs = "$Out/logs/$probe"
    $marker = "$($probe.ToUpperInvariant()) PASS exit=0"
    switch ($probe) {
        multi { & $runner $image -Output $logs -Expect $marker @multiDriver }
        ime { & $runner $image -Output $logs -Expect $marker @imeDriver }
        hid {
            & $runner $image -Output $logs -Expect $marker,'B=1 N=1' @hidDriver
            & $runner $image -Output "$Out/logs/mouse" -Expect $marker,'wheel=1 move=1 down=1 up=1' @pointerDriver
        }
        save {
            & $runner $image -Output $logs -Expect $marker,'restore=0'
            & $runner $image -Output "$Out/logs/restore" -Expect $marker,'restore=1' -GameArguments restore -ProfileSource "$logs/user"
        }
        tone { Invoke-PS4Tone $runner $image $logs }
        default { & $runner $image -Output $logs -Expect $marker }
    }
}
$options = @()
if ($PackageVersion) { $options += "-p:WindPlatformPackageVersion=$PackageVersion" }
dotnet publish "$PSScriptRoot/PS4Host.csproj" -c Release -o "$Out/publish" -p:ArtifactsPath="$Out/build" -p:NuGetAudit=false -m:2 @options |
    Tee-Object -FilePath "$Out/publish.log"
if ($PackageVersion) {
    $assets = Get-Content "$Out/build/obj/PS4Host/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
    foreach ($id in 'WindEngine.Platforms.PS4.Homebrew','WindEngine.Graphics.Gnm','WindEngine') {
        $local = "$PSScriptRoot/../../artifacts/packages/$id.$PackageVersion.nupkg"
        $hash = [Convert]::FromHexString((Get-FileHash -LiteralPath $local -Algorithm SHA512).Hash)
        if ($assets.libraries["$id/$PackageVersion"].sha512 -cne [Convert]::ToBase64String($hash)) {
            throw "Restored $id does not match the local feed."
        }
    }
}
$package = "$Out/publish/PS4Host.pkg"
$logs = "$Out/logs"
& $runner $package -Output "$logs/host" -TimeoutSeconds 90 -Expect @(
    'PAD C# PASS exit=0','AUDIO.CS PASS exit=0','PS4HOST saves and UTF-8 settings PASS',
    'PS4HOST empty event queue','PS4HOST simulated suspend, duplicate status and resume PASS',
    'PS4HOST background cache and GC PASS','PS4HOST PASS exit=0')
& $runner $package -Output "$logs/host-multi" -GameArguments multi -Expect 'MULTI PASS exit=0','video=1920x1080' @multiDriver
& $runner $package -Output "$logs/host-ime" -GameArguments ime -Expect 'IME PASS exit=0','accepted replacement','IME WAIT reopen','secure refusal PASS' @imeDriver
& $runner $package -Output "$logs/host-hid" -GameArguments keyboard -Expect 'HID PASS exit=0','committed text and release' @hidDriver
& $runner $package -Output "$logs/host-mouse" -Expect 'HID PASS exit=0','down/up queued, wheel=120' @pointerDriver
& $runner $package -Output "$logs/host-save" -GameArguments save -Expect 'SAVE PASS exit=0','restore=False'
& $runner $package -Output "$logs/host-restore" -GameArguments restore -Expect 'SAVE PASS exit=0','restore=True' -ProfileSource "$logs/host-save/user"
& "$PSScriptRoot/verify-saves.ps1" -Logs $logs
Invoke-PS4Tone $runner $package "$logs/host-tone" -Managed
if ($StressSeconds) {
    & $runner $package -Output "$logs/host-stress" -GameArguments 'stress',"$StressSeconds" -TimeoutSeconds ($StressSeconds + 90) -Expect 'STRESS PASS exit=0' -ProcessStarted {
        param($app, $directory)
        $clock = [Diagnostics.Stopwatch]::StartNew()
        $path = "$directory/emulator-memory.csv"
        [IO.File]::WriteAllText($path, "elapsedMs,privateBytes,workingSetBytes`n")
        while (!$app.WaitForExit(5000)) {
            $app.Refresh()
            if ($app.HasExited) { break }
            [IO.File]::AppendAllText($path, "$($clock.ElapsedMilliseconds),$($app.PrivateMemorySize64),$($app.WorkingSet64)`n")
        }
    }
}
$publish = "$Out/build/obj/PS4Host/release/openorbis"
$record = Get-Content -LiteralPath "$publish/package.json" -Raw | ConvertFrom-Json
$evidence = (New-Item -ItemType Directory "$Out/evidence").FullName
foreach ($file in 'audit.log','bindings.json','package.json') {
    Copy-Item -LiteralPath "$publish/$file" -Destination $evidence
}
foreach ($run in Get-ChildItem -LiteralPath $logs -Directory) {
    $result = Get-Content -LiteralPath "$run/result.json" -Raw | ConvertFrom-Json
    if (!$result.passed -or $result.guestExitCode -ne 0 -or $result.timedOut -or $result.unexpectedCritical) {
        throw "Missing or failed guest result in $run"
    }
    if ($run.Name -like 'host*' -and ($record.pkgSha256 -ne $result.packageSha256 -or $record.ebootSha256 -ne $result.imageSha256)) {
        throw "Package or image mismatch in $run"
    }
    $snapshot = (New-Item -ItemType Directory "$evidence/$($run.Name)").FullName
    foreach ($file in 'guest.log','result.json','tone.json','files.json','emulator-memory.csv') {
        if (Test-Path -LiteralPath "$run/$file") { Copy-Item -LiteralPath "$run/$file" -Destination $snapshot }
    }
}
Write-Host 'PASS native and managed PS4Host checks from one package'
Write-Host "Compact logs: $evidence"
