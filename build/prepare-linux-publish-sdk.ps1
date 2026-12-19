#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Feed,
    [ValidateSet('linux-x64', 'linux-arm64', 'linux-riscv64', 'linux-loongarch64',
                 'linux-musl-x64', 'linux-musl-arm64', 'linux-musl-riscv64', 'linux-musl-loongarch64')]
    [string]$RuntimeIdentifier = 'linux-x64',
    [string]$Version
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$EngineSource = Split-Path $PSScriptRoot -Parent
$Feed = [IO.Path]::GetFullPath($Feed)
$tools = Join-Path $EngineSource 'tools/WindEngine.Publish'
$lock = Get-Content -LiteralPath (Join-Path $tools 'toolchains.json') -Raw | ConvertFrom-Json
$work = Join-Path ([IO.Path]::GetTempPath()) ('windengine-sdk-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$pack = Join-Path $EngineSource 'build/pack-windows-aot.ps1'

function Get-LockedArchive($Entry) {
    $filename = ([uri]$Entry.url).Segments[-1]
    $archive = Join-Path $work $filename
    curl.exe --fail --silent --show-error --location --retry 3 --output $archive $Entry.url
    if ((Get-FileHash -LiteralPath $archive).Hash -ne $Entry.sha256) {
        throw "SHA-256 mismatch for $filename."
    }
    return $archive
}

try {
    $archive = Get-LockedArchive $lock.llvmMingw
    tar.exe -xf $archive -C $work
    $llvmDirectory = [IO.Path]::GetFileNameWithoutExtension($archive)
    $arguments = @{
        Target = $RuntimeIdentifier
        Version = $Version
        SysLib = Join-Path $work "syslib/$RuntimeIdentifier"
        LlvmMingw = Join-Path $work $llvmDirectory
        OutputDirectory = $Feed
        WorkingDirectory = $work
    }
    $prepare = @($RuntimeIdentifier, $work)
    $community = $lock.communitySdk.$RuntimeIdentifier
    if ($community) {
        $prepare += @('--restore-feed', $Feed)
        $communityPacks = Join-Path $work 'community-packs'
        python "$tools/stage-community-packs.py" (Get-LockedArchive $community) $RuntimeIdentifier $communityPacks

        $runtime = Join-Path $work 'runtime'
        git init --quiet $runtime
        git -C $runtime config core.longpaths true
        git -C $runtime config core.autocrlf false
        git -C $runtime fetch --no-tags --depth 1 "$($lock.libnxRuntime.repository).git" $lock.libnxRuntime.commit
        git -C $runtime checkout --detach $lock.libnxRuntime.commit
        $versions = Join-Path $runtime 'artifacts/obj'
        New-Item -ItemType Directory -Force $versions | Out-Null
        Get-ChildItem -LiteralPath (Join-Path $runtime 'eng/native/version') -File |
            Where-Object Extension -in '.h', '.c' | Copy-Item -Destination $versions

        $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
        $vs = & $vswhere -latest -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
        if (!$vs) { throw 'Visual Studio x64 C++ tools are required for the community NativeAOT JIT.' }
        Import-Module (Join-Path $vs 'Common7/Tools/Microsoft.VisualStudio.DevShell.dll')
        Enter-VsDevShell -VsInstallPath $vs -SkipAutomaticLocation -DevCmdArguments '-arch=amd64 -host_arch=amd64'
        $vsCMake = Join-Path $vs 'Common7/IDE/CommonExtensions/Microsoft/CMake'
        $env:PATH = "$(Join-Path $vsCMake 'CMake/bin');$(Join-Path $vsCMake 'Ninja');$env:PATH"
        $jit = Join-Path $work 'community-jit'
        $arch = ($RuntimeIdentifier -split '-')[-1]
        cmake -S (Join-Path $runtime 'src/coreclr') -B $jit -G Ninja -DCMAKE_BUILD_TYPE=Release `
            -DCLR_CMAKE_HOST_ARCH=x64 -DCLR_CMAKE_TARGET_ARCH=x64 -DCLR_CMAKE_TARGET_OS=windows `
            -DCLI_CMAKE_FALLBACK_OS=win10 -DCLR_CMAKE_BUILD_COMMUNITY_ALTJITS=1
        cmake --build $jit --parallel ([Environment]::ProcessorCount) --target "clrjit_unix_${arch}_x64"
        $arguments.CommunityPacks = $communityPacks
        $arguments.JitDirectory = Join-Path $jit 'jit'
        $arguments.LibnxRuntime = $runtime
    }
    python (Join-Path $tools 'prepare-syslib.py') @prepare
    & $pack @arguments
} finally {
    $stage = (Resolve-Path -LiteralPath $work).Path
    if ([IO.Path]::GetDirectoryName($stage) -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
        [IO.Path]::GetFileName($stage) -match '^windengine-sdk-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}
