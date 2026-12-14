param(
    [Parameter(Mandatory)][string]$PhoneRefs,
    [Parameter(Mandatory)][string]$PackageRoot,
    [Parameter(Mandatory)][string]$Stage
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$engine = (Resolve-Path "$PSScriptRoot/../../..").Path
$toolRoot = (Resolve-Path -LiteralPath $PackageRoot).Path
$sdk = (Resolve-Path $PhoneRefs).Path
$Stage = (New-Item -ItemType Directory -Force $Stage).FullName
if ([Reflection.AssemblyName]::GetAssemblyName("$sdk/mscorlib.dll").Version.ToString() -ne '2.0.5.0') {
    throw 'Expected Windows Phone 7.1 SDK reference assemblies.'
}
function Invoke-PhoneBuild([string[]]$Arguments) {
    dotnet @Arguments
    if ($LASTEXITCODE) { throw "Build failed: $($Arguments[0])" }
}
Push-Location $engine
try {
    Invoke-PhoneBuild @('build', 'src/WindEngine', '-c', 'Release', '-f', 'net10.0',
        '-p:WindEngineWP7=true', '--artifacts-path', "$Stage/modern")
    $tool = "$toolRoot/tools/net10.0/ILBackport.dll"
    $out = (New-Item -ItemType Directory -Force "$Stage/phone").FullName
    $runtime = "$toolRoot/tools/wp7"
    $assets = Get-Content "$Stage/modern/obj/WindEngine/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
    foreach ($inputVersion in 'StbTrueTypeSharp/1.26.13','StbImageSharp/2.30.16') {
        if (!$assets.targets['net10.0'].ContainsKey($inputVersion)) { throw "WP7 runtime requires $inputVersion" }
    }
    foreach ($file in 'Legacy.dll','ILBackport.Png.dll','ILBackport.Zstd.dll','StbTrueTypeSharp.dll',
        'StbImageSharp.dll','ICSharpCode.SharpZipLib.dll','LICENSE.SharpZipLib.txt','THIRD-PARTY.wp7.txt') {
        Copy-Item -LiteralPath "$runtime/$file" -Destination $out -Force
    }
    Copy-Item -LiteralPath "$toolRoot/LICENSE" -Destination $out -Force
    $source = "$Stage/modern/bin/WindEngine/release_net10.0/WindEngine.dll"
    Invoke-PhoneBuild @($tool, $source, $out, $sdk, $sdk, "$PSScriptRoot/Core.json")
} finally { Pop-Location }
