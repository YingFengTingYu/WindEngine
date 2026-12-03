param([string]$EditorData, [string]$OutputDirectory, [int[]]$Seeds = @(-9, 0, 1, 6, 31, 63))
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$EditorData) {
    $installed = @(Get-ChildItem "$env:ProgramFiles/Unity/Hub/Editor" -Directory -ErrorAction SilentlyContinue |
        Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'Editor/Data/PlaybackEngines/windowsstandalonesupport/Variations/il2cpp/Managed/UnityEngine.CoreModule.dll') })
    if ($installed.Count -ne 1) { throw 'Pass -EditorData for the Unity installation with Windows IL2CPP playback support.' }
    $EditorData = Join-Path $installed[0].FullName 'Editor/Data'
}
$data = (Resolve-Path -LiteralPath $EditorData).Path
$player = Join-Path $data 'PlaybackEngines/windowsstandalonesupport'
$unity = Join-Path $player 'Variations/il2cpp/Managed'
$aotBcl = Join-Path $player 'il2cpp/unityaot/x64/lib'
$mono = Join-Path $data 'MonoBleedingEdge/bin/mono.exe'
$lib = Join-Path $data 'MonoBleedingEdge/lib/mono/4.5'
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/unity-libraries' }
$out = (New-Item -ItemType Directory -Force $OutputDirectory).FullName
$guest = Join-Path $out 'UnityWorkloads.dll'
$aotGuest = Join-Path $out 'UnityWorkloads.Il2Cpp.dll'
$oracle = Join-Path $out 'UnityReference.exe'
$log = Join-Path $out 'unity-mono.log'
$version = (Get-Item (Join-Path $data '../Unity.exe')).VersionInfo.ProductVersion
Write-Host "Unity $version"
& $mono --version | Select-Object -First 1
$paths = foreach ($profile in @($lib, (Join-Path $data 'UnityReferenceAssemblies/unity-4.8-api'), (Join-Path $player 'il2cpp/unityaot/x64/lib'))) {
    foreach ($file in 'mscorlib.dll', 'System.dll', 'System.Core.dll') { Join-Path $profile $file }
}
$paths += Join-Path $unity 'UnityEngine.CoreModule.dll'
$aotAssemblies = @('System.Runtime', 'System.Private.CoreLib', 'netstandard', 'System.Collections.Specialized')
$paths += $aotAssemblies | ForEach-Object { Join-Path $aotBcl "$_.dll" }
$inventory = foreach ($file in $paths) {
    [ordered]@{ path = $file; assembly = [Reflection.AssemblyName]::GetAssemblyName($file).FullName; sha256 = (Get-FileHash -LiteralPath $file).Hash }
}
$inventory | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $out 'assemblies.json')
$compiler = Join-Path $lib 'csc.exe'
$options = @('/nologo', '/noconfig', '/nostdlib', '/optimize+', "/r:$lib/mscorlib.dll", "/r:$lib/System.dll", "/r:$lib/System.Core.dll",
    "/r:$lib/Facades/netstandard.dll", "/r:$unity/UnityEngine.CoreModule.dll")
& $mono $compiler @options /target:library "/out:$guest" (Join-Path $PSScriptRoot 'UnityWorkloads.cs.txt')
if ($LASTEXITCODE) { throw 'Unity workload compilation failed.' }
& $mono $compiler @options /target:exe "/r:$guest" "/out:$oracle" (Join-Path $PSScriptRoot 'UnityReference.cs.txt')
if ($LASTEXITCODE) { throw 'Unity reference compilation failed.' }
$previous = $env:MONO_PATH
try {
    $env:MONO_PATH = $unity
    & $mono $oracle @Seeds *> $log
    if ($LASTEXITCODE) { throw "Unity Mono oracle failed. See $log." }
} finally { $env:MONO_PATH = $previous }
$aotReferences = $aotAssemblies | ForEach-Object { "/r:$aotBcl/$_.dll" }
$csc = Get-ChildItem "$data/DotNetSdk/sdk/*/Roslyn/bincore/csc.dll" | Select-Object -First 1
dotnet $csc.FullName /nologo /noconfig /nostdlib /target:library /optimize+ /define:UNITY_IL2CPP_BCL @aotReferences "/r:$unity/UnityEngine.CoreModule.dll" "/out:$aotGuest" (Join-Path $PSScriptRoot 'UnityWorkloads.cs.txt')
if ($LASTEXITCODE) { throw 'IL2CPP reference-profile compilation failed.' }
$sdk = Join-Path $out 'sdk'
dotnet build $PSScriptRoot -c Release --artifacts-path $sdk --nologo -v:q
if ($LASTEXITCODE) { throw 'Building the source mod VM and runner failed.' }
dotnet (Join-Path $sdk 'bin/UnityLibraries/release/UnityLibraries.dll') $player $guest $log $aotGuest @Seeds | Tee-Object -FilePath (Join-Path $out 'vm.log')
if ($LASTEXITCODE) { throw 'The VM and Unity Mono results differ.' }
