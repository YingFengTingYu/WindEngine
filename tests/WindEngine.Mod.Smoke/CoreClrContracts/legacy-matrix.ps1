param([switch]$CompareLeanClr, [string]$OutputDirectory, [string]$ModPackageVersion)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
$revision = '9a8ce810b75da72cc0c0e55c2c21480f9287c64c'
$cache = Join-Path $repo 'artifacts/coreclr-contracts/archives'
$source = Join-Path $cache "leanclr-$revision"
if (!$OutputDirectory) { $OutputDirectory = Join-Path $cache 'legacy-results' }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$null = New-Item -ItemType Directory -Force -Path $cache, $OutputDirectory
$zip = Join-Path $cache 'upstream.zip'
if (!(Test-Path -LiteralPath $zip)) {
    Invoke-WebRequest "https://codeload.github.com/focus-creative-games/leanclr/zip/$revision" -OutFile $zip
}
if ((Get-FileHash -LiteralPath $zip).Hash -ne 'DAB330D0C954B5F8AFC9D58256C394F48DB7769D2A05FB45122CF67C4BA1E6F5') { throw 'Unexpected upstream source archive.' }
if (!(Test-Path -LiteralPath $source)) { Expand-Archive -LiteralPath $zip -DestinationPath $cache }
$project = Join-Path $source 'src/tests/managed-net10/ManagedNet10.LegacyTests/ManagedNet10.LegacyTests.csproj'
dotnet build $project -c Release -v:q *> (Join-Path $OutputDirectory 'guest-build.log')
if ($LASTEXITCODE) { throw 'The original .NET 10 historical test DLL did not build.' }
$runnerOptions = @()
if ($ModPackageVersion) { $runnerOptions += "-p:ModPackageVersion=$ModPackageVersion" }
dotnet run --project $PSScriptRoot -c Release @runnerOptions -- $source --legacy-matrix $OutputDirectory
if ($LASTEXITCODE) { throw 'The Wind inventory runner failed.' }
if (!$CompareLeanClr) { return }

# Test oracle only. The SDK and native players never link this executable.
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
$cmake = Join-Path $vs 'Common7/IDE/CommonExtensions/Microsoft/CMake/CMake/bin/cmake.exe'
$ninja = Join-Path $vs 'Common7/IDE/CommonExtensions/Microsoft/CMake/Ninja/ninja.exe'
& (Join-Path $vs 'Common7/Tools/Launch-VsDevShell.ps1') -Arch amd64 -HostArch amd64 -SkipAutomaticLocation
$build = Join-Path $cache 'coreclr-runner'
& $cmake -S (Join-Path $source 'src/tools/leanrun') -B $build -G Ninja "-DCMAKE_MAKE_PROGRAM=$ninja" '-DCMAKE_BUILD_TYPE=Release' '-DLEANCLR_BCL_ADAPTER=CORECLR_NET10' *> (Join-Path $OutputDirectory 'oracle-configure.log')
if ($LASTEXITCODE) { throw 'The original leanrun did not configure.' }
& $cmake --build $build --target leanrun --parallel 2 *> (Join-Path $OutputDirectory 'oracle-build.log')
if ($LASTEXITCODE) { throw 'The original leanrun did not compile.' }
python (Join-Path $source 'scripts/dotnet10/fetch-corelib.py') --rid win-x64 --version 10.0.8
if ($LASTEXITCODE) { throw 'Could not obtain the upstream core library.' }
$bcl = Join-Path $source 'out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0'
if ((Get-FileHash (Join-Path $bcl 'System.Private.CoreLib.dll')).Hash -ne '5B6700E2802AFDB2CC4863B096760A66442E89FD6EE5EDB718C697AE5CF33DDC') { throw 'Unexpected upstream reference CoreLib.' }
python (Join-Path $source 'scripts/dotnet10/legacy-matrix.py') --runner (Join-Path $build 'bin/leanrun.exe') --runtime $bcl --output (Join-Path $OutputDirectory 'leanclr.json') --workers 2 *> (Join-Path $OutputDirectory 'oracle-matrix.log')
if ($LASTEXITCODE) { throw 'Original LeanCLR inventory failed to run.' }
& (Join-Path $PSScriptRoot 'compare-legacy.ps1') -WindDirectory $OutputDirectory -OracleDirectory $OutputDirectory -Check
