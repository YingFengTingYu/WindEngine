[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Player,
    [Parameter(Mandatory)] [string] $ModPackageVersion,
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$originalPlayer = Get-Item -LiteralPath $Player
if (!$OutputDirectory) {
    $OutputDirectory = Join-Path $root 'artifacts/mod-reflection-binder/language-tfms/replay'
}
$output = (New-Item -ItemType Directory -Path $OutputDirectory -Force).FullName

function Read-Image([string] $Path) {
    $stream = [IO.File]::OpenRead($Path)
    $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
    try {
        $image = [ordered]@{
            path = $Path
            sha256 = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
            machine = $pe.PEHeaders.CoffHeader.Machine.ToString()
            format = $pe.PEHeaders.PEHeader.Magic.ToString()
            managedMetadata = $pe.HasMetadata
        }
        if ($pe.HasMetadata) {
            $image.corFlags = $pe.PEHeaders.CorHeader.Flags.ToString()
            $metadata = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
            $image.references = @(
                foreach ($handle in $metadata.AssemblyReferences) {
                    $reference = $metadata.GetAssemblyReference($handle)
                    [ordered]@{
                        name = $metadata.GetString($reference.Name)
                        version = $reference.Version.ToString()
                        publicKeyOrToken = [Convert]::ToHexString($metadata.GetBlobBytes($reference.PublicKeyOrToken))
                    }
                }
            )
            foreach ($handle in $metadata.GetAssemblyDefinition().GetCustomAttributes()) {
                $attribute = $metadata.GetCustomAttribute($handle)
                if ($attribute.Constructor.Kind -ne 'MemberReference') { continue }
                $constructor = $metadata.GetMemberReference([System.Reflection.Metadata.MemberReferenceHandle] $attribute.Constructor)
                if ($constructor.Parent.Kind -ne 'TypeReference') { continue }
                $type = $metadata.GetTypeReference([System.Reflection.Metadata.TypeReferenceHandle] $constructor.Parent)
                if ($metadata.GetString($type.Namespace) -eq 'System.Runtime.Versioning' -and
                    $metadata.GetString($type.Name) -eq 'TargetFrameworkAttribute') {
                    $value = $metadata.GetBlobReader($attribute.Value)
                    if ($value.ReadUInt16() -ne 1) { throw "Invalid custom attribute in $Path" }
                    $image.targetFramework = $value.ReadSerializedString()
                }
            }
        }
        return $image
    } finally { $pe.Dispose() }
}

$hostImage = Read-Image $originalPlayer.FullName
if ($hostImage.machine -ne 'Amd64' -or $hostImage.managedMetadata) {
    throw 'Expected the published Windows x64 NativeAOT Hello.Mod.exe.'
}

$projects = [ordered]@{ VisualBasicAwards = 'vbproj'; FSharpAwards = 'fsproj' }
$fixtures = @{}
foreach ($framework in 'net10.0', 'net11.0') {
    foreach ($name in $projects.Keys) {
        $project = Join-Path $root "samples/Hello/examples/Hello.Mod/Guests/$name/$name.$($projects[$name])"
        $bin = Join-Path $output "fixtures/$framework/$name"
        & dotnet build $project -c Release --nologo --artifacts-path (Join-Path $output "sdk/$framework") `
            -o $bin "-p:TargetFramework=$framework" "-p:TargetFrameworks=$framework" "-p:WindEngineVersion=$ModPackageVersion"
        if ($LASTEXITCODE) { throw "Could not build $name for $framework." }
        $image = Read-Image (Join-Path $bin "$name.dll")
        $version = $framework.Substring(3)
        if ($image.targetFramework -ne ".NETCoreApp,Version=v$version" -or
            $image.references.Where({ $_.name -eq 'System.Runtime' }).version -ne "$version.0.0") {
            throw "$name did not reference the expected $framework framework."
        }
        $fixtures["$framework/$name"] = $image
    }
}

$runs = foreach ($vb in 'net10.0', 'net11.0') {
    foreach ($fs in 'net10.0', 'net11.0') {
        $name = "vb-$vb-fs-$fs"
        $stage = (New-Item -ItemType Directory -Path (Join-Path $output $name) -Force).FullName
        $exe = Join-Path $stage $originalPlayer.Name
        Copy-Item -LiteralPath $originalPlayer.FullName -Destination $exe -Force
        $mods = (New-Item -ItemType Directory -Path (Join-Path $stage 'mods') -Force).FullName
        Get-ChildItem -LiteralPath (Join-Path $originalPlayer.DirectoryName 'mods') | Copy-Item -Destination $mods -Recurse -Force
        $gameLibraries = Join-Path $originalPlayer.DirectoryName 'game-libraries'
        if (Test-Path -LiteralPath $gameLibraries) { Copy-Item -LiteralPath $gameLibraries -Destination $stage -Recurse -Force }
        $vbImage = $fixtures["$vb/VisualBasicAwards"]
        $fsImage = $fixtures["$fs/FSharpAwards"]
        foreach ($image in $vbImage, $fsImage) {
            $assembly = [IO.Path]::GetFileNameWithoutExtension($image.path)
            $destination = Join-Path $mods "$assembly/$assembly.dll"
            Copy-Item -LiteralPath $image.path -Destination $destination -Force
            if ((Get-FileHash -LiteralPath $destination).Hash -ne $image.sha256) { throw "Invalid staged DLL for $assembly." }
        }
        if ((Get-FileHash -LiteralPath $exe).Hash -ne $hostImage.sha256) { throw 'The staged player differs from the original.' }

        $log = Join-Path $stage 'player.log'
        Push-Location $stage
        try { & $exe --verify *> $log; $code = $LASTEXITCODE } finally { Pop-Location }
        $trace = @(Get-Content -LiteralPath $log -TotalCount 9)
        $passed = $code -eq 0 -and $trace[3] -match '^\+ C# and Math\.NET\s+34$' -and
            $trace[4] -match '^\+ VB\s+38$' -and $trace[5] -match '^\+ F#\s+114$' -and
            $trace[8] -match '^Unload all\s+11$'
        Write-Host "$name exit=$code passed=$passed log=$log"
        [ordered]@{
            vb = $vbImage
            fs = $fsImage
            playerSha256 = $hostImage.sha256
            stagedLanguageFiles = @(Get-ChildItem -LiteralPath @((Join-Path $mods 'VisualBasicAwards'), (Join-Path $mods 'FSharpAwards')) -Name)
            exitCode = $code
            passed = $passed
            scoreTrace = $trace
            log = $log
        }
    }
}

$result = Join-Path $output 'results.json'
[ordered]@{ player = $hostImage; modPackageVersion = $ModPackageVersion; runs = @($runs) } |
    ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $result -Encoding utf8
if (@($runs.Where({ !$_.passed })).Count) { throw "NativeAOT score verification failed. See $result" }
Write-Output $result
