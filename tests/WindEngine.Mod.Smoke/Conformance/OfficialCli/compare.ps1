param(
    [string]$ReferenceDirectory,
    [string]$OutputDirectory,
    [switch]$PublishedPackage,
    [string]$PackageDirectory,
    [ValidateRange(1, 2)][int]$BuildJobs = 2
)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.Parent.FullName
$cache = Join-Path $repo 'artifacts/leanclr-conformance'
$work = Join-Path $cache 'official-cli'
$build = Join-Path $work 'build'
if (!$ReferenceDirectory) { $ReferenceDirectory = Join-Path $repo 'artifacts/mod-conformance-final/default' }
$runName = if ($PublishedPackage) { 'published' } else { 'current' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $work $runName }
$ReferenceDirectory = (Resolve-Path -LiteralPath $ReferenceDirectory).Path
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$null = New-Item -ItemType Directory -Force -Path $build, $OutputDirectory

$revision = '71e023be66f17e98f649c5316903b861a5f852bd'
$expectedHash = 'BA4F7CC7F5E7E2AEB0D1176CB02D51928FF4159268468AD59EDF880A08584F3B'
$zip = Join-Path $cache 'upstream.zip'
$source = Join-Path $cache "source/leanclr-$revision"
if (!(Test-Path -LiteralPath $zip)) {
    Invoke-WebRequest "https://codeload.github.com/focus-creative-games/leanclr/zip/$revision" -OutFile $zip
}
if ((Get-FileHash -LiteralPath $zip).Hash -ne $expectedHash) { throw "Unexpected upstream archive hash for $zip." }
if (!(Test-Path -LiteralPath $source)) { Expand-Archive -LiteralPath $zip -DestinationPath (Join-Path $cache 'source') }

# Test builds can share the checkout. Verify the actual sources and Mono libraries used by the CLI.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($zip)
$sha = [Security.Cryptography.SHA256]::Create()
try {
    $prefix = "leanclr-$revision/"
    foreach ($entry in $archive.Entries) {
        if (!$entry.Name -or !$entry.FullName.StartsWith($prefix, [StringComparison]::Ordinal)) { continue }
        $relative = $entry.FullName.Substring($prefix.Length)
        if ($relative -notmatch '^src/(runtime/|tools/leanrun/|libraries/mono-4\.5/)') { continue }
        $stream = $entry.Open()
        try { $archived = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') } finally { $stream.Dispose() }
        if ((Get-FileHash -LiteralPath (Join-Path $source $relative)).Hash -ne $archived) { throw "Changed upstream input $relative." }
    }
} finally {
    $sha.Dispose()
    $archive.Dispose()
}

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'Install the MSVC x64 toolchain and CMake tools for Windows.' }
$cmake = Join-Path $vs 'Common7/IDE/CommonExtensions/Microsoft/CMake/CMake/bin/cmake.exe'
$ninja = Join-Path $vs 'Common7/IDE/CommonExtensions/Microsoft/CMake/Ninja/ninja.exe'
& (Join-Path $vs 'Common7/Tools/Launch-VsDevShell.ps1') -Arch amd64 -HostArch amd64 -SkipAutomaticLocation
$configureLog = Join-Path $build 'configure.log'
$buildLog = Join-Path $build 'build.log'
& $cmake -S (Join-Path $source 'src/tools/leanrun') -B $build -G Ninja "-DCMAKE_MAKE_PROGRAM=$ninja" '-DCMAKE_BUILD_TYPE=Release' '-DLEANCLR_HOST=NATIVE' '-DLEANCLR_FORCE_PORTABLE=OFF' '-DLEANCLR_BCL_ADAPTER=MONO' *> $configureLog
if ($LASTEXITCODE) { throw "CMake configure failed. See $configureLog." }
& $cmake --build $build --target leanrun --parallel $BuildJobs *> $buildLog
if ($LASTEXITCODE) { throw "CMake build failed. See $buildLog." }

$project = Join-Path $PSScriptRoot 'OfficialCli.csproj'
$managed = Join-Path $work "dotnet-$runName"
$options = @('-c', 'Release', '-m:1', '--artifacts-path', $managed, '-p:BuildInParallel=false', '-p:NuGetAudit=false', '--nologo', '-v:q')
$pin = '0.0.0-local.gd55342d9830b4eab8996396d86e42b8a'
$packages = @{
    'WindEngine.Mod.DotNet' = '435E1A381CBC55D7C337A9034393281EBF4516DB607CD7FBBE642DEFB13D1A34'
    'WindEngine.Mod' = '8AB8921B4E6D3586E720349A70E75A19A9528F5D7EFFA7E74EF4B03038674A13'
}
if ($PublishedPackage) {
    if (!$PackageDirectory) { $PackageDirectory = Join-Path $repo 'artifacts/packages' }
    $PackageDirectory = (Resolve-Path -LiteralPath $PackageDirectory).Path
    foreach ($id in $packages.Keys) {
        $file = Join-Path $PackageDirectory "$id.$pin.nupkg"
        if ((Get-FileHash -LiteralPath $file).Hash -ne $packages[$id]) { throw "Unexpected package snapshot $file." }
    }
    $options += '-p:PublishedComparison=true', "-p:RestoreAdditionalProjectSources=$PackageDirectory"
}
dotnet build $project @options
if ($LASTEXITCODE) { throw 'Managed comparison runner build failed.' }
$runner = Join-Path $managed 'bin/OfficialCli/release/OfficialCli.dll'
if ($PublishedPackage) {
    foreach ($id in $packages.Keys) {
        $archive = [IO.Compression.ZipFile]::OpenRead((Join-Path $PackageDirectory "$id.$pin.nupkg"))
        try {
            $stream = $archive.GetEntry("lib/net10.0/$id.dll").Open()
            try { $expectedDll = (Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
        } finally { $archive.Dispose() }
        if ((Get-FileHash -LiteralPath (Join-Path (Split-Path $runner) "$id.dll")).Hash -ne $expectedDll) { throw "Unpinned $id assembly in the runner." }
    }
}
$executable = Join-Path $build 'bin/leanrun.exe'
dotnet $runner $ReferenceDirectory $executable (Join-Path $source 'src/libraries/mono-4.5') $OutputDirectory
if ($LASTEXITCODE) { throw "Official CLI comparison failed. See $OutputDirectory." }
& (Join-Path $PSScriptRoot 'report.ps1') -Directory $OutputDirectory -PublishedPackage:$PublishedPackage
