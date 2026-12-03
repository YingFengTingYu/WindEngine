param(
    [Parameter(Mandatory)][string]$Runner,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$GlobalFixtureDirectory,
    [hashtable]$GuestImages = @{},
    [hashtable[]]$Suites,
    [ValidateSet('x64', 'x86')][string]$DesktopArchitecture = 'x86'
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/../../../..").Path
$tests = Join-Path $repo 'tests/WindEngine.Mod.Smoke'
$runnerPath = (Resolve-Path -LiteralPath $Runner).Path
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdk = Join-Path $out 'sdk'
$desktop = if ($DesktopArchitecture -eq 'x86') {
    Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'dotnet/dotnet.exe'
} else {
    (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
}
$desktopInfo = & $desktop --info
if ($LASTEXITCODE -or !(($desktopInfo -join "`n") -match "Architecture:\s+$DesktopArchitecture")) {
    throw "An $DesktopArchitecture desktop CLR is required for the comparison."
}
$desktopInfo | Set-Content "$out/desktop-info.txt"

function Invoke-Sdk([string[]]$Arguments) {
    & dotnet @Arguments
    if ($LASTEXITCODE) { throw "dotnet $($Arguments[0]) failed with status $LASTEXITCODE." }
}

function Stage-Suite($Name, $Guest, $Type, $Framework, [string[]]$Selectors, $Dependency) {
    $directory = [IO.Directory]::CreateDirectory((Join-Path $out $Name)).FullName
    $file = Split-Path $Guest -Leaf
    $guestPath = Join-Path $directory $file
    Copy-Item -LiteralPath $Guest -Destination $guestPath
    Copy-Item -LiteralPath ([IO.Path]::ChangeExtension($Guest, '.runtimeconfig.json')) -Destination $directory
    $guestRecord = @{ file = "$Name/$file"; sha256 = (Get-FileHash -LiteralPath $guestPath).Hash }
    $dependencyRecord = $null
    if ($Dependency) {
        $dependencyName = Split-Path $Dependency -Leaf
        $dependencyPath = Join-Path $directory $dependencyName
        Copy-Item -LiteralPath $Dependency -Destination $dependencyPath
        $dependencyRecord = @{ file = "$Name/$dependencyName"; sha256 = (Get-FileHash -LiteralPath $dependencyPath).Hash }
    }
    $expectedRuntime = @{ 'net10.0' = '10.0.15'; 'net11.0' = '11.0.0' }[$Framework]
    foreach ($selector in $Selectors) {
        $expectedPath = Join-Path $directory "$selector.stdout.log"
        $errorPath = Join-Path $directory "$selector.stderr.log"
        & $desktop --fx-version $expectedRuntime $guestPath $selector > $expectedPath 2> $errorPath
        $exit = $LASTEXITCODE
        if ($exit -or (Get-Item $errorPath).Length -or !(Get-Item $expectedPath).Length) {
            throw "Desktop CLR did not produce clean stdout for $Name/$selector. See $directory."
        }
        $adapter = Join-Path $directory "$selector.adapter.dll"
        Invoke-Sdk @($runnerPath, '--emit-adapter', $guestPath, $Type, $selector, $adapter)
        [ordered]@{
            suite = $Name; selector = $selector; targetFramework = $Framework
            desktopArchitecture = $DesktopArchitecture; desktopRuntime = $expectedRuntime; desktopExit = $exit
            guest = $guestRecord; dependency = $dependencyRecord
            adapter = @{ file = "$Name/$selector.adapter.dll"; sha256 = (Get-FileHash -LiteralPath $adapter).Hash }
            expected = @{ file = "$Name/$selector.stdout.log"; sha256 = (Get-FileHash -LiteralPath $expectedPath).Hash }
        }
    }
}

function Write-Manifest($cases) {
    $runnerSdk = [Reflection.AssemblyName]::GetAssemblyName((Join-Path (Split-Path $runnerPath) 'WindEngine.Mod.dll'))
    [ordered]@{ adapterSdkAssemblyVersion = $runnerSdk.Version.ToString(); cases = $cases } |
        ConvertTo-Json -Depth 7 | Set-Content "$out/manifest.json"
    Write-Output "Prepared $($cases.Count) cases and their desktop references in $out."
}

if ($PSBoundParameters.ContainsKey('Suites')) {
    $cases = @(foreach ($suite in $Suites) { Stage-Suite @suite })
    Write-Manifest $cases
    return
}

$targets = 'net10.0','net11.0'
$guests = $GuestImages.Clone()
foreach ($target in $targets) {
    $suite = "LinqSetOperators-$target"
    if (!$guests[$suite]) {
        $linqSdk = Join-Path $sdk $suite
        Invoke-Sdk @('build', "$tests/LinqSetOperators/LinqSetOperators.csproj", '-c', 'Release', '--artifacts-path',
            $linqSdk, '--nologo', '-v:q', "-p:GuestTargetFramework=$target")
        $guests[$suite] = "$linqSdk/bin/LinqSetOperators/release/LinqSetOperators.dll"
    }
}
if (!$guests.NumericConversions) {
    Invoke-Sdk @('build', "$tests/NumericConversions/NumericConversions.csproj", '-c', 'Release', '--artifacts-path', $sdk, '--nologo', '-v:q')
    $guests.NumericConversions = "$sdk/bin/NumericConversions/release/NumericConversions.dll"
}
if (!$guests['RangeSlices-net10.0'] -or !$guests['RangeSlices-net11.0']) {
    Invoke-Sdk @('build', "$tests/RangeSlices/RangeSlices.csproj", '-c', 'Release', '--artifacts-path', $sdk, '--nologo', '-v:q')
    foreach ($target in $targets) {
        $guests["RangeSlices-$target"] ??= "$sdk/bin/RangeSlices/release_$target/RangeSlices.dll"
    }
}

$globals = [IO.Directory]::CreateDirectory((Join-Path $sdk 'module-globals')).FullName
$frameworkTool = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
$sdkVersion = (dotnet --version).Trim()
$sdkPath = dotnet --list-sdks | Where-Object { $_.StartsWith("$sdkVersion [") } | Select-Object -First 1
if ($sdkPath -notmatch '\[(.+)\]$') { throw "Could not locate SDK $sdkVersion." }
$csc = Join-Path $Matches[1] "$sdkVersion/Roslyn/bincore/csc.dll"
if ($GlobalFixtureDirectory) {
    foreach ($file in 'Probe.dll','GlobalFixture.dll','Probe.runtimeconfig.json') {
        Copy-Item -LiteralPath (Join-Path $GlobalFixtureDirectory $file) -Destination $globals
    }
} else {
    & "$frameworkTool/ilasm.exe" /dll "/output:$globals/GlobalFixture.dll" "$tests/ModuleGlobals/GlobalFixture.il" > "$globals/ilasm.log"
    if ($LASTEXITCODE) { throw 'The module global fixture did not assemble.' }
    Invoke-Sdk @($csc, '/nologo', '/noconfig', '/nostdlib', '/optimize+', '/target:exe', "/r:$frameworkTool/mscorlib.dll",
        "/r:$globals/GlobalFixture.dll", "/out:$globals/Probe.dll", "$tests/ModuleGlobals/Probe.cs")
    '{"runtimeOptions":{"tfm":"net10.0","rollForward":"Disable","framework":{"name":"Microsoft.NETCore.App","version":"10.0.15"}}}' |
        Set-Content "$globals/Probe.runtimeconfig.json"
}
@'
using System;

public static class PrivateDependencyProbe
{
    public static void Main() => PrivateCall();

    public static void PrivateCall() => Console.WriteLine("result=" + Marker.TypeOnly());
}
'@ | Set-Content "$globals/PrivateDependencyProbe.cs"
Invoke-Sdk @($csc, '/nologo', '/noconfig', '/nostdlib', '/optimize+', '/target:exe', "/r:$frameworkTool/mscorlib.dll",
    "/r:$globals/GlobalFixture.dll", "/out:$globals/PrivateDependencyProbe.dll", "$globals/PrivateDependencyProbe.cs")
Copy-Item "$globals/Probe.runtimeconfig.json" "$globals/PrivateDependencyProbe.runtimeconfig.json"

$cases = @(
    foreach ($target in $targets) {
        $suite = "LinqSetOperators-$target"
        Stage-Suite $suite $guests[$suite] 'SetQueries' $target `
            @('OrderAndDuplicates', 'ByKey', 'DeferredEnumeration', 'NullArguments', 'SetOperand', 'ChainedUnion', 'ElementCopies')
    }
    Stage-Suite 'NumericConversions' $guests.NumericConversions 'ConversionCases' 'net10.0' `
        @('SignedSingle', 'UnsignedSingle', 'Checked')
    foreach ($target in $targets) {
        $suite = "RangeSlices-$target"
        Stage-Suite $suite $guests[$suite] 'SliceCases' $target `
            @('Slicing', 'Covariance', 'StructCopies', 'IndexAndRange', 'Validation', 'Activations')
    }
    Stage-Suite 'ModuleGlobals' "$globals/Probe.dll" 'Probe' 'net10.0' `
        @('Enumeration', 'Binding', 'IdentityAndExecution', 'EmptyModule', 'RvaData') "$globals/GlobalFixture.dll"
    Stage-Suite 'PrivateDll' "$globals/PrivateDependencyProbe.dll" 'PrivateDependencyProbe' 'net10.0' `
        @('PrivateCall') "$globals/GlobalFixture.dll"
)
Write-Manifest $cases
