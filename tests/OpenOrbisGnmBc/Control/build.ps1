#requires -Version 7.3
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Out,
    [string]$Probe = "$PSScriptRoot/probe.c",
    [string]$Toolchain = $env:OO_PS4_TOOLCHAIN,
    [string]$Native = "$PSScriptRoot/../../../src/graphics/WindEngine.Graphics.Gnm/Native"
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$env:OO_PS4_TOOLCHAIN = (Resolve-Path -LiteralPath $Toolchain).Path
$Out = [IO.Directory]::CreateDirectory($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out)).FullName
$Toolchain = $env:OO_PS4_TOOLCHAIN
$lib = "$Toolchain/lib"
$src = (Resolve-Path -LiteralPath $Native).Path
$flags = @('--target=x86_64-ps4-elf', '-march=x86-64-v2', '-fPIC', '-O2',
           '-Wall', '-Wextra', '-Werror', '-std=c11', '-isysroot', $Toolchain, '-isystem', "$Toolchain/include", "-I$src")
clang @flags -c "$src/wind_gnm.c" -o "$Out/wind_gnm.o"
clang @flags -c $Probe -o "$Out/probe.o"
llvm-ar rcs "$Out/libwind_gnm.a" "$Out/wind_gnm.o"
ld.lld -m elf_x86_64 -pie --script "$Toolchain/link.x" --eh-frame-hdr -L $lib -o "$Out/probe.elf" "$Out/probe.o" "$Out/libwind_gnm.a" -lc -lkernel -lSceGnmDriver -lSceVideoOut "$lib/crt1.o" "$lib/crti.o" "$lib/crtn.o"
# create-fself embeds its input name in the module metadata.
Push-Location -LiteralPath $Out
try {
    & "$env:OO_PS4_TOOLCHAIN/bin/windows/create-fself.exe" '-in=probe.elf' '-out=probe.oelf' --eboot './eboot.bin' --paid 0x3800000000000011
}
finally { Pop-Location }
$headers = llvm-readelf -h -l -d "$Out/probe.elf"
$headers | ForEach-Object { $_.TrimEnd() } | Set-Content "$Out/readelf.txt"
$needed = @($headers | Select-String '\(NEEDED\).*\[(.+)\]' | ForEach-Object { $_.Matches[0].Groups[1].Value })
if (($headers -match '^\s*INTERP\s') -or
    (Compare-Object @('libkernel.so', 'libSceGnmDriver.so', 'libSceVideoOut.so') $needed)) {
    throw "Unexpected program interpreter or dependencies in $Out/probe.elf"
}
