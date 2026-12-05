#requires -Version 7.2
param(
    [Parameter(Mandatory)]
    [ValidateSet('linux-x64','linux-arm64','linux-riscv64','linux-loongarch64','linux-musl-x64','linux-musl-arm64','linux-musl-riscv64','linux-musl-loongarch64','switch-arm64')]
    [string]$Target,
    [string]$Version,
    [string]$SysLib, [string]$LlvmMingw, [string]$CommunityPacks, [string]$JitDirectory,
    [string]$LibnxRuntime, [string]$DevkitPro, [string]$OutputDirectory = "$PSScriptRoot/../artifacts/packages",
    [string]$WorkingDirectory = "$PSScriptRoot/../artifacts/publish-sdk/$Target"
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/..").Path
if (!$Version) {
    $versions = ([xml](Get-Content "$repo/tools/WindEngine.Publish/Platform/Version.props" -Raw)).Project.PropertyGroup
    $Version = if ($Target -eq 'switch-arm64') { $versions.WindPublishSwitchSdkVersion } else { $versions.WindPublishSdkVersion }
}
$source = "$repo/tools/WindEngine.Publish"
$work = [IO.Path]::GetFullPath($WorkingDirectory)
New-Item -Force -ItemType Directory $work, $OutputDirectory | Out-Null
$id = "WindEngine.Publish.$Target"
$spec = [xml]'<package><metadata><id/><version/><authors>WindEngine contributors</authors><description>Windows x64 NativeAOT publishing tools for WindEngine.</description><packageTypes><packageType name="MSBuildSdk"/></packageTypes></metadata><files/></package>'
$spec.package.metadata.id = $id
$spec.package.metadata.version = $Version
function Add-File([string]$Path, [string]$Destination) {
    $entry = $spec.CreateElement('file')
    $entry.SetAttribute('src', (Resolve-Path -LiteralPath $Path).Path)
    $entry.SetAttribute('target', (Join-Path $Destination ([IO.Path]::GetFileName($Path))))
    [void]$spec.DocumentElement.SelectSingleNode('files').AppendChild($entry)
}
function Add-Directory([string]$Path, [string]$Destination) {
    $directory = (Resolve-Path -LiteralPath $Path).Path
    foreach ($file in Get-ChildItem -LiteralPath $directory -File -Recurse) {
        $relative = [IO.Path]::GetRelativePath($directory, $file.FullName)
        Add-File $file.FullName (Join-Path $Destination ([IO.Path]::GetDirectoryName($relative)))
    }
}
$arch = ($Target -split '-')[-1]
$musl = $Target.Contains('-musl-')
$community = $arch -in @('riscv64','loongarch64')
$rid = $Target
$framework = '10.0.15'
$ids = @{x64='x86_64';arm64='aarch64';riscv64='riscv64';loongarch64='loongarch64'}
$interpreters = @{x64='/lib64/ld-linux-x86-64.so.2';arm64='/lib/ld-linux-aarch64.so.1';riscv64='/lib/ld-linux-riscv64-lp64d.so.1';loongarch64='/lib64/ld-linux-loongarch-lp64d.so.1'}
$interp = if ($musl) { '/lib/ld-musl-' + $ids[$arch] + '.so.1' } else { $interpreters[$arch] }
foreach ($name in 'Sdk.props','Sdk.targets','Publish.targets') { Add-File "$source/$name" 'Sdk' }
if ($Target -eq 'switch-arm64') {
    $rid = 'linux-arm64'
    $framework = '10.0.11'
    $revision = git -C $LibnxRuntime rev-parse HEAD
    if ($LASTEXITCODE -ne 0 -or $revision -ne '2fac67549650a080379267f7315963eff13d0634') { throw 'Unexpected NativeAOT_libnx revision.' }
    Add-File "$source/Switch.targets" 'Sdk'
    Add-File "$source/package-switch.ps1" 'Sdk'
    Add-File "$JitDirectory/clrjit_universal_arm64_x64.dll" 'host'
    foreach ($name in 'Libnx.NativeAOT.targets','Libnx.PartialNativeLibraries.targets','linker-aot.ld') { Add-File "$LibnxRuntime/ports/libnx/$name" 'runtime' }
    Add-File "$LibnxRuntime/artifacts/libnx/interop/directpinvoke.txt" 'runtime/interop'
    $native = "$LibnxRuntime/artifacts/obj/libnx/runtime"
    foreach ($file in 'nativeaot/Bootstrap/dll/libbootstrapperdll.a','nativeaot/Runtime/Full/libRuntime.WorkstationGC.a','nativeaot/Runtime/Full/libstandalonegc-disabled.a',
        'nativeaot/Runtime/eventpipe/libeventpipe-disabled.a','shared_minipal/libaotminipal.a','libSystem.Native.a','libSystem.IO.Compression.Native.a',
        'libSystem.Security.Cryptography.Native.Libnx.a','_deps/fetchzlibng-build/libz.a','_deps/brotli-build/libbrotlienc.a','_deps/brotli-build/libbrotlidec.a','_deps/brotli-build/libbrotlicommon.a') { Add-File "$native/$file" 'runtime/lib' }
    Add-Directory "$DevkitPro/devkitA64" 'devkitpro/devkitA64'
    foreach ($part in 'libnx','portlibs/switch') { Add-Directory "$DevkitPro/$part" "devkitpro/$part" }
    foreach ($tool in 'elf2nro','elf2nso','nacptool','npdmtool') { Add-File "$DevkitPro/tools/bin/$tool.exe" 'devkitpro/tools/bin' }
    Add-Directory "$DevkitPro/licenses/switch-tools" 'licenses/switch-tools'
    Add-Directory "$repo/licenses/components/Switch" 'licenses/switch'
    Add-File "$LibnxRuntime/src/native/external/zlib-ng/LICENSE.md" 'licenses/zlib-ng'
    Add-File "$LibnxRuntime/src/native/external/brotli/LICENSE" 'licenses/brotli'
} else {
    Add-File "$source/Linux.targets" 'Sdk'
    $bin = "$LlvmMingw/bin"
    foreach ($file in 'ld.lld.exe','libLLVM-23.dll','libc++.dll','libunwind.dll') { Add-File "$bin/$file" 'host' }
    Add-File "$LlvmMingw/LICENSE.TXT" 'licenses/llvm'
    Add-Directory "$SysLib/licenses" 'licenses/syslib'
    # Alpine startup objects can carry compressed DWARF. The Windows LLD distribution
    # has no zlib support. Strip only the debug sections of our packaged CRT objects.
    foreach ($file in 'Scrt1.o','crti.o','crtn.o','crtbeginS.o','crtendS.o') {
        & "$bin/llvm-objcopy.exe" --strip-debug "$SysLib/$file" "$work/$file"
        if ($LASTEXITCODE -ne 0) { throw "Could not prepare $file for $Target." }
        Add-File "$work/$file" 'syslib'
    }
    foreach ($file in 'libgcc.a','libgcc_s.so.1') { Add-File "$SysLib/$file" 'syslib' }
    if ($musl) { Add-File "$SysLib/libc.so" 'syslib' }
    else {
        foreach ($file in 'libc.so.6','libc_nonshared.a','libpthread.so.0','librt.so.1','libdl.so.2','libm.so.6') { Add-File "$SysLib/$file" 'syslib' }
        Add-File (Join-Path $SysLib ([IO.Path]::GetFileName($interp))) 'syslib'
    }
    if ($community) {
        $framework = if ($arch -eq 'riscv64') { '10.0.9' } else { '10.0.10' }
        Add-File "$JitDirectory/clrjit_unix_${arch}_x64.dll" 'host'
        Add-File "$SysLib/libatomic.so.1" 'syslib'
        if ($Target -eq 'linux-loongarch64') {
            Add-File "$SysLib/libcrypto.so.3" 'syslib'
            Add-File "$SysLib/libssl.so.3" 'syslib'
        }
        foreach ($name in "Microsoft.NETCore.App.Runtime.$rid","Microsoft.NETCore.App.Runtime.NativeAOT.$rid") {
            Add-Directory "$CommunityPacks/$name/$framework" "packs/$name/$framework"
        }
    }
}
if ($community -or $Target -eq 'switch-arm64') {
    Add-File "$LibnxRuntime/LICENSE.TXT" 'licenses/dotnet'
    Add-File "$LibnxRuntime/THIRD-PARTY-NOTICES.TXT" 'licenses/dotnet'
}
@"
<Project><PropertyGroup>
  <WindPublishTarget>$Target</WindPublishTarget>
  <WindPublishRid>$rid</WindPublishRid>
  <WindArch>$arch</WindArch>
  <WindCommunity>$($community.ToString().ToLowerInvariant())</WindCommunity>
  <WindMusl>$($musl.ToString().ToLowerInvariant())</WindMusl>
  <WindInterpreter>$interp</WindInterpreter>
  <RuntimeFrameworkVersion>$framework</RuntimeFrameworkVersion>
</PropertyGroup></Project>
"@ | Set-Content "$work/Target.props"
Add-File "$work/Target.props" 'Sdk'
$nuspec = "$work/$id.nuspec"
$spec.Save($nuspec)
dotnet pack $nuspec -o $OutputDirectory
if ($LASTEXITCODE -ne 0) { throw "Could not pack $id." }
