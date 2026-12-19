#requires -Version 7.3
[CmdletBinding()]
param(
    [string]$Out = "$PSScriptRoot/../../artifacts/ps4host/$(Get-Date -Format yyyyMMdd-HHmmssfff)",
    [string]$Sdk = $env:OPENORBIS_SDK
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
. "$Sdk/activate.ps1"
$Out = (New-Item -ItemType Directory -Force $Out).FullName
$tc = $env:OO_PS4_TOOLCHAIN
$lib = "$tc/lib"
foreach ($probe in 'pad','audio') {
    [string[]]$modules = if ($probe -eq 'pad') { '-lScePad','-lSceUserService' } else { '-lSceAudioOut' }
    $dest = (New-Item -ItemType Directory "$Out/$probe").FullName
    Push-Location $dest
    try {
        clang --target=x86_64-ps4-elf -march=x86-64-v2 -fPIC -O2 -Wall -Wextra -Werror -std=c11 -isysroot $tc -isystem "$tc/include" -c "$PSScriptRoot/Control/$probe.c" -o probe.o
        ld.lld -m elf_x86_64 -pie --script "$tc/link.x" --eh-frame-hdr -L $lib -o app.elf probe.o @modules -lc -lkernel "$lib/crt1.o" "$lib/crti.o" "$lib/crtn.o"
        & "$tc/bin/windows/create-fself.exe" "-in=app.elf" "-out=app.oelf" --eboot "./eboot.bin" --paid 0x3800000000000011
        llvm-readelf -h -l -d app.elf | Set-Content readelf.txt
    } finally { Pop-Location }
    & "$Sdk/run-shadps4.ps1" "$dest/eboot.bin" -Output "$Out/logs/$probe" -Expect "$($probe.ToUpperInvariant()) PASS exit=0"
}
dotnet publish "$PSScriptRoot/PS4Host.csproj" -c Release -o "$Out/publish" -p:ArtifactsPath="$Out/build" -p:NuGetAudit=false |
    Tee-Object -FilePath "$Out/publish.log"
& "$Sdk/run-shadps4.ps1" "$Out/publish/PS4Host.pkg" -Output "$Out/logs/host" -TimeoutSeconds 90 -Expect @(
    'PAD C# PASS exit=0','AUDIO.CS PASS exit=0','PS4HOST saves and UTF-8 settings PASS',
    'PS4HOST background cache and GC PASS','PS4HOST PASS exit=0')
