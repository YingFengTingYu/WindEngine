param(
    [Parameter(Mandatory)][string]$Object, [Parameter(Mandatory)][string]$Output,
    [string]$Assets, [string]$Platform, [string]$Deko, [string]$Title, [string]$Author,
    [string]$Version, [string]$Icon, [string]$ApplicationId, [long]$SaveSize, [long]$JournalSize
)
$ErrorActionPreference = 'Stop'
if (!$Author) { $Author = 'WindEngine' }
function Invoke-Tool([string]$Program, [string[]]$Arguments) {
    & $Program @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Program exited with $LASTEXITCODE." }
}
$kit = (Resolve-Path "$PSScriptRoot/../devkitpro").Path.Replace('\', '/')
$runtime = (Resolve-Path "$PSScriptRoot/../runtime").Path
$env:DEVKITPRO = $kit
$gcc = "$kit/devkitA64/bin/aarch64-none-elf"
$outputPath = [IO.Path]::GetFullPath($Output)
$work = Join-Path (Split-Path $outputPath) 'libnx'
New-Item -ItemType Directory -Force $work | Out-Null
$flags = @('-O2', '-march=armv8-a+crc+crypto', '-mtune=cortex-a57', '-mtp=soft', '-ftls-model=local-exec',
    '-fPIE', '-ffunction-sections', '-fdata-sections', '-D__SWITCH__', '-DEGL_NO_X11', "-I$kit/libnx/include", "-I$kit/portlibs/switch/include")
if ($ApplicationId) {
    if ($ApplicationId -notmatch '^[0-9a-fA-F]{16}$' -or $ApplicationId -eq '0000000000000000') { throw 'Invalid application ID.' }
    foreach ($size in @($SaveSize, $JournalSize)) {
        if ($size -le 0 -or $size % 0x4000 -ne 0) { throw 'Save and journal sizes must be positive multiples of 16 KiB.' }
    }
    $flags += "-DWIND_SWITCH_APPLICATION_ID=0x${ApplicationId}ULL"
}
$objects = foreach ($source in @("$Platform/main.c", "$Platform/audio.c", "$Platform/input.c", "$Platform/platform.c", "$Deko/Native/deko3d.c")) {
    $obj = Join-Path $work (([IO.Path]::GetFileNameWithoutExtension($source)) + '.o')
    Invoke-Tool "$gcc-gcc.exe" ($flags + @('-c', $source, '-o', $obj))
    $obj
}
$archives = @('libRuntime.WorkstationGC.a', 'libaotminipal.a', 'libSystem.Native.a', 'libSystem.Security.Cryptography.Native.Libnx.a',
    'libSystem.IO.Compression.Native.a', 'libz.a', 'libbrotlienc.a', 'libbrotlidec.a', 'libbrotlicommon.a', 'libstandalonegc-disabled.a', 'libeventpipe-disabled.a')
$link = $flags + @("-specs=$kit/libnx/switch.specs") + $objects + @($Object, '-Wl,--whole-archive', "$runtime/lib/libbootstrapperdll.a",
    '-Wl,--no-whole-archive', '-Wl,--start-group') + @($archives | ForEach-Object { "$runtime/lib/$_" }) +
    @("-L$kit/libnx/lib", "-L$kit/portlibs/switch/lib", '-lmbedcrypto', '-ldeko3d', '-lEGL', '-ldrm_nouveau', '-lglapi', '-lstdc++',
    '-lnx', '-lm', '-Wl,--end-group', '-Wl,--eh-frame-hdr', "-Wl,-T,$runtime/linker-aot.ld", '-o', "$work/application.elf")
Invoke-Tool "$gcc-g++.exe" $link
$nacp = "$work/application.nacp"
$metadata = @('--create', $Title, $Author, $Version, $nacp)
if ($ApplicationId) { $metadata += "--titleid=$ApplicationId" }
Invoke-Tool "$kit/tools/bin/nacptool.exe" $metadata
if ($ApplicationId) {
    $data = [IO.File]::ReadAllBytes($nacp)
    if ($data.Length -ne 0x4000) { throw 'Unexpected NACP length.' }
    $data[0x3025] = 1
    [BitConverter]::GetBytes($SaveSize).CopyTo($data, 0x3080)
    [BitConverter]::GetBytes($JournalSize).CopyTo($data, 0x3088)
    [IO.File]::WriteAllBytes($nacp, $data)
}
if (!(Test-Path -LiteralPath $Assets -PathType Container)) { throw "Missing game RomFS directory: $Assets" }
$arguments = @("$work/application.elf", "$work/application.nro", "--nacp=$nacp", "--romfsdir=$Assets")
if ($Icon) { $arguments += "--icon=$Icon" }
Invoke-Tool "$kit/tools/bin/elf2nro.exe" $arguments
Copy-Item -LiteralPath "$work/application.nro" -Destination $outputPath -Force
