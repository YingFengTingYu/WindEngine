param([string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$root = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root 'artifacts/mod-structure-imports' }
$out = (New-Item -ItemType Directory -Force $OutputDirectory).FullName
$source = Join-Path $PSScriptRoot 'native.c'
if ($IsWindows) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
    $vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    $arch = [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString().ToLowerInvariant()
    $compiler = Get-ChildItem "$vs/VC/Tools/MSVC/*/bin/Hostx64/$arch/cl.exe" | Sort-Object FullName -Descending | Select-Object -First 1
    if (!$compiler) { throw "Install the Visual C++ build tools for $arch." }
    $native = Join-Path $out 'windengine_abi_fixture.dll'
    & $compiler.FullName /nologo /c /O2 /GS- "/Fo$out/reference.obj" $source
    if ($LASTEXITCODE) { throw 'Building the native CLR oracle failed.' }
    & (Join-Path $compiler.Directory.FullName 'link.exe') /nologo /dll /noentry /nodefaultlib "/out:$native" "$out/reference.obj"
} else {
    $native = Join-Path $out 'libwindengine_abi_fixture.so'
    $flags = if ($IsMacOS) { @('-dynamiclib') } else { @('-shared','-fPIC') }
    & cc @flags -O2 $source -o $native
}
if ($LASTEXITCODE) { throw 'Linking the native CLR oracle failed.' }
dotnet build (Join-Path $PSScriptRoot 'Runner/Runner.csproj') -c Release --nologo -v:q --artifacts-path "$out/sdk" -o "$out/runner"
if ($LASTEXITCODE) { throw 'Building the managed probe failed.' }
dotnet "$out/runner/Runner.dll" $native
if ($LASTEXITCODE) { throw 'Structure import comparison failed.' }
