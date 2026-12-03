#Requires -Version 7.0
param([string]$OutputDirectory, [switch]$CompareLeanClr)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-linked-modules/oracle' }
$output = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$sdkVersion = (dotnet --version).Trim()
$sdkLine = dotnet --list-sdks | Where-Object { $_.StartsWith("$sdkVersion [") } | Select-Object -First 1
if ($sdkLine -notmatch '\[(.+)\]$') { throw "Could not locate SDK $sdkVersion." }
$sdkRoot = $Matches[1]
$compiler = Join-Path $sdkRoot "$sdkVersion/Roslyn/bincore/csc.dll"
$runtimeVersions = @{}
foreach ($line in (dotnet --list-runtimes)) {
    if ($line -match '^Microsoft\.NETCore\.App ((10|11)\.\d+\.\d+) \[') {
        $version, $major = [version]$Matches[1], $Matches[2]
        if (!$runtimeVersions[$major] -or $version -gt $runtimeVersions[$major]) {
            $runtimeVersions[$major] = $version
        }
    }
}
if (!$runtimeVersions['10'] -or !$runtimeVersions['11']) { throw 'Install both .NET 10 and .NET 11 runtimes.' }

function New-Fixture($Directory, $Extension, $References) {
    $null = [IO.Directory]::CreateDirectory($Directory)
    $arguments = @('/nologo','/noconfig','/nostdlib','/deterministic','/optimize+',"/pathmap:$PSScriptRoot=/fixture")
    $arguments += @($References | ForEach-Object { "/r:$_" })
    $module = Join-Path $Directory 'LinkedWidget.netmodule'
    $manifest = Join-Path $Directory "Manifest.$Extension"
    $payloads = [ordered]@{
        ShortPayload = 'alpha'; LongPayload = 'a longer second value'; EmptyPayload = ''
    }
    $resourceArguments = foreach ($payload in $payloads.GetEnumerator()) {
        $resourcePath = Join-Path $Directory "$($payload.Key).txt"
        [IO.File]::WriteAllText($resourcePath, $payload.Value)
        "/resource:$resourcePath,$($payload.Key)"
    }
    dotnet $compiler @arguments @resourceArguments /target:module "/out:$module" (Join-Path $PSScriptRoot 'LinkedWidget.cs')
    if ($LASTEXITCODE) { throw 'The module did not compile.' }
    dotnet $compiler @arguments /target:exe "/addmodule:$module" "/out:$manifest" (Join-Path $PSScriptRoot 'Manifest.cs')
    if ($LASTEXITCODE) { throw 'The manifest did not link.' }
    dotnet $compiler @arguments /target:exe "/r:$manifest" "/out:$Directory/Consumer.$Extension" (Join-Path $PSScriptRoot 'Consumer.cs')
    if ($LASTEXITCODE) { throw 'The consumer did not compile.' }
}

function Read-FixtureMetadata($Image) {
    $pe = [Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($Image))
    try {
        $metadata = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        [ordered]@{
            isAssembly = $metadata.IsAssembly
            hashAlgorithm = if ($metadata.IsAssembly) { $metadata.GetAssemblyDefinition().HashAlgorithm.ToString() }
            sha256 = (Get-FileHash -LiteralPath $Image).Hash
            assemblyFiles = @(
                foreach ($handle in $metadata.AssemblyFiles) {
                    $file = $metadata.GetAssemblyFile($handle)
                    @{ name = $metadata.GetString($file.Name); containsMetadata = $file.ContainsMetadata
                        hash = [Convert]::ToHexString($metadata.GetBlobBytes($file.HashValue)) }
                }
            )
            exportedTypes = @(
                foreach ($handle in $metadata.ExportedTypes) {
                    $type = $metadata.GetExportedType($handle)
                    @{ name = $metadata.GetString($type.Name); implementation = $type.Implementation.Kind.ToString() }
                }
            )
            manifestResources = @(
                foreach ($handle in $metadata.ManifestResources) {
                    $resource = $metadata.GetManifestResource($handle)
                    @{ name = $metadata.GetString($resource.Name); offset = $resource.Offset
                        implementation = $resource.Implementation.Kind.ToString() }
                }
            )
            fixtureDefinitions = @(
                foreach ($handle in $metadata.TypeDefinitions) {
                    $type = $metadata.GetTypeDefinition($handle)
                    if ($metadata.GetString($type.Namespace) -eq 'Fixture') { $metadata.GetString($type.Name) }
                }
            )
            fixtureReferences = @(
                foreach ($handle in $metadata.TypeReferences) {
                    $type = $metadata.GetTypeReference($handle)
                    if ($metadata.GetString($type.Namespace) -eq 'Fixture') {
                        @{ name = $metadata.GetString($type.Name); scope = $type.ResolutionScope.Kind.ToString() }
                    }
                }
            )
        }
    } finally { $pe.Dispose() }
}

$frameworkReference = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8/mscorlib.dll'
if (!(Test-Path -LiteralPath $frameworkReference)) { throw 'Install the .NET Framework 4.8 targeting pack.' }
$fixture = Join-Path $output 'net48'
New-Fixture $fixture 'exe' @($frameworkReference)
$moduleImage = Join-Path $fixture 'LinkedWidget.netmodule'
$manifestImage = Join-Path $fixture 'Manifest.exe'
$consumerImage = Join-Path $fixture 'Consumer.exe'
$moduleMetadata = Read-FixtureMetadata $moduleImage
$manifestMetadata = Read-FixtureMetadata $manifestImage
$consumerMetadata = Read-FixtureMetadata $consumerImage
if ($moduleMetadata.isAssembly -or $moduleMetadata.fixtureDefinitions.Count -ne 1 -or
    $moduleMetadata.fixtureDefinitions[0] -cne 'LinkedWidget' -or !$manifestMetadata.isAssembly -or
    $manifestMetadata.hashAlgorithm -cne 'Sha1' -or $manifestMetadata.assemblyFiles.Count -ne 1 -or
    $manifestMetadata.assemblyFiles[0].name -cne 'LinkedWidget.netmodule' -or !$manifestMetadata.assemblyFiles[0].containsMetadata -or
    $manifestMetadata.assemblyFiles[0].hash -cne (Get-FileHash -LiteralPath $moduleImage -Algorithm SHA1).Hash -or
    $manifestMetadata.exportedTypes.Count -ne 1 -or $manifestMetadata.exportedTypes[0].name -cne 'LinkedWidget' -or
    $manifestMetadata.exportedTypes[0].implementation -cne 'AssemblyFile' -or
    $manifestMetadata.manifestResources.Count -ne 3 -or
    @($manifestMetadata.manifestResources | Where-Object implementation -cne 'AssemblyFile').Count -ne 0 -or
    @($manifestMetadata.manifestResources.offset | Sort-Object -Unique).Count -ne 3 -or
    $manifestMetadata.fixtureReferences.Count -ne 1 -or $manifestMetadata.fixtureReferences[0].name -cne 'LinkedWidget' -or
    $manifestMetadata.fixtureReferences[0].scope -cne 'ModuleReference' -or
    $consumerMetadata.fixtureReferences.Count -ne 1 -or $consumerMetadata.fixtureReferences[0].name -cne 'LinkedWidget' -or
    $consumerMetadata.fixtureReferences[0].scope -cne 'AssemblyReference') {
    throw 'Roslyn did not produce the expected module, manifest and consumer metadata.'
}

$runs = [ordered]@{ framework = @{ kind = 'framework'; directory = $fixture } }
foreach ($major in '10','11') {
    $runtimeConfig = Join-Path $fixture "Runtime$major.runtimeconfig.json"
    @{runtimeOptions = @{rollForward = 'Disable'; framework = @{name = 'Microsoft.NETCore.App'; version = $runtimeVersions[$major].ToString()}}} |
        ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $runtimeConfig -Encoding utf8
    $runs["desktop$major"] = @{ kind = 'desktop'; directory = $fixture; config = $runtimeConfig }
}

$archives = Join-Path $repo 'artifacts/coreclr-contracts/archives'
$monoCache = Join-Path $repo 'artifacts/leanclr-conformance'
$monoRevision = '71e023be66f17e98f649c5316903b861a5f852bd'
$coreRevision = '9a8ce810b75da72cc0c0e55c2c21480f9287c64c'
if ($CompareLeanClr) {
    $monoRunner = Join-Path $monoCache 'official-cli/build/bin/leanrun.exe'
    $monoLibrary = Join-Path $monoCache "source/leanclr-$monoRevision/src/libraries/mono-4.5"
    $coreRunner = Join-Path $archives 'coreclr-runner/bin/leanrun.exe'
    $coreLibrary = Join-Path $archives "leanclr-$coreRevision/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0"
    if (!(Test-Path -LiteralPath $monoRunner) -or !(Test-Path -LiteralPath "$monoLibrary/mscorlib.dll") -or
        !(Test-Path -LiteralPath $coreRunner) -or !(Test-Path -LiteralPath "$coreLibrary/System.Private.CoreLib.dll")) {
        throw 'Prepare both pinned LeanCLR builds with Conformance/OfficialCli/compare.ps1 and CoreClrContracts/legacy-matrix.ps1 -CompareLeanClr.'
    }

    # leanrun probes a .dll filename for each assembly name.
    Copy-Item -LiteralPath $manifestImage -Destination (Join-Path $fixture 'Manifest.dll')
    Copy-Item -LiteralPath $consumerImage -Destination (Join-Path $fixture 'Consumer.dll')
    $runs['leanclrMono'] = @{ kind = 'leanclr'; directory = $fixture; runner = $monoRunner; bcl = $monoLibrary; revision = $monoRevision }

    $coreFixture = Join-Path $output 'net10-leanclr'
    $refPackRoot = Join-Path (Split-Path $sdkRoot) 'packs/Microsoft.NETCore.App.Ref'
    $refPack = Get-ChildItem -LiteralPath $refPackRoot -Directory -Filter '10.0.*' |
        Where-Object { $_.Name -match '^10\.0\.\d+$' } |
        Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
    if (!$refPack) { throw 'Install the .NET 10 targeting pack.' }
    $ref10 = Join-Path $refPack.FullName 'ref/net10.0'
    New-Fixture $coreFixture 'dll' @("$ref10/System.Runtime.dll", "$ref10/System.Console.dll")
    $runs['leanclrCore'] = @{ kind = 'leanclr'; directory = $coreFixture; runner = $coreRunner; bcl = $coreLibrary; revision = $coreRevision }
}

$methods = [ordered]@{
    ManifestOnly = '42'; ManifestType = 'Fixture.Manifest'; LinkedLookup = 'Fixture.LinkedWidget'
    LinkedCall = '42'; GetModules = '2'; GetTypes = 'manifest=True linked=True'; Consumer = '42'
}
$frameworkMethods = [ordered]@{ LinkedResources = 'linked resources verified' }
function Get-Methods($Name) {
    $methods.Keys
    if ($Name -eq 'framework') { $frameworkMethods.Keys }
}
$report = [ordered]@{
    sdkVersion = $sdkVersion
    frameworkRelease = Get-ItemPropertyValue -LiteralPath 'HKLM:/SOFTWARE/Microsoft/NET Framework Setup/NDP/v4/Full' -Name Release
    runtimeVersions = @{ net10 = $runtimeVersions['10'].ToString(); net11 = $runtimeVersions['11'].ToString() }
    metadata = @{ module = $moduleMetadata; manifest = $manifestMetadata; consumer = $consumerMetadata }
    runtimes = $runs
    observations = [ordered]@{}
}
foreach ($name in $runs.Keys) {
    $run = $runs[$name]
    if ($run.kind -eq 'leanclr') { $run['runnerSha256'] = (Get-FileHash -LiteralPath $run.runner).Hash }
    $report.observations[$name] = [ordered]@{}
    foreach ($method in (Get-Methods $name)) {
        $log = Join-Path $output "$name-$method.log"
        $isConsumer = $method -eq 'Consumer'
        $assemblyName = if ($isConsumer) { 'Consumer' } else { 'Manifest' }
        $exe = Join-Path $run.directory "$assemblyName.exe"
        $dispatch = @(if (!$isConsumer) { $method })
        if ($run.kind -eq 'framework') {
            & $exe @dispatch *> $log
        } elseif ($run.kind -eq 'desktop') {
            dotnet exec --runtimeconfig $run.config $exe @dispatch *> $log
        } else {
            $selector = if ($isConsumer) { 'Consumer::LinkedCall' } else { "Fixture.Manifest::$method" }
            & $run.runner -l $run.directory -l $run.bcl -e $selector $assemblyName *> $log
        }
        $exit = $LASTEXITCODE
        $lines = @(Get-Content -LiteralPath $log | ForEach-Object { $_.Trim().TrimStart([char]0xfeff).Trim() } |
            Where-Object { $_ -and $_ -ne 'ok!' })
        $report.observations[$name][$method] = @{ exit = $exit; output = $lines }
    }
}
$report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $output 'observations.json') -Encoding utf8

foreach ($name in $runs.Keys) {
    foreach ($method in (Get-Methods $name)) {
        $actual = $report.observations[$name][$method]
        $value = $actual.output -join ' '
        $expected = if ($frameworkMethods.Contains($method)) { $frameworkMethods[$method] } else { $methods[$method] }
        if ($name -eq 'framework' -or $method -in 'ManifestOnly','ManifestType') {
            $passed = $actual.exit -eq 0 -and $value -ceq $expected
        } elseif ($runs[$name].kind -eq 'desktop') {
            $passed = $actual.exit -eq 1 -and $value -match '^System\.IO\.FileLoadException .*single file assemblies are supported.*0x8013101E'
        } elseif ($method -eq 'GetModules') {
            $passed = $actual.exit -eq 0 -and $value -ceq '1'
        } elseif ($method -eq 'GetTypes') {
            $passed = $actual.exit -eq 0 -and $value -ceq 'manifest=True linked=False'
        } else {
            $passed = $actual.exit -eq -1073740791
        }
        if (!$passed) { throw "Unexpected $name/$method result (exit $($actual.exit)) $value. See $output." }
    }
}
Write-Output "Verified $($methods.Count) observations each across $($runs.Keys -join ', '), plus linked resources on CLR 4. Results are in $output."
