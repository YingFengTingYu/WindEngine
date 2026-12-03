param([Parameter(Mandatory)][string]$Destination, [string]$Version, [switch]$VerifyManaged)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
$revision = '9a8ce810b75da72cc0c0e55c2c21480f9287c64c'
$upstream = Join-Path $repo "artifacts/coreclr-contracts/archives/leanclr-$revision"
$assets = 'ReflectionMetadataTests.dll','StructMarshalTests.dll','AssemblyStreamTests.dll','StreamFixture.dll'
$artifacts = Join-Path $repo 'artifacts/standalone-contracts/player'
$run = (New-Item -Type Directory -Force (Join-Path $artifacts ("runs/" + [Guid]::NewGuid().ToString('N')))).FullName
$stage = (New-Item -Type Directory -Force $Destination).FullName
$inputs = @{}
foreach ($line in Get-Content (Join-Path $PSScriptRoot 'sources.sha256')) {
    $hash, $file = $line -split ' ', 2
    if ($file -eq 'LICENSE' -or $file -match '^src/tests/(reflection-metadata|struct-marshal)/') { $inputs[$file] = $hash }
}
foreach ($line in Get-Content (Join-Path $PSScriptRoot '../AssemblyStreams/sources.sha256')) {
    $hash, $file = $line -split ' ', 2
    $inputs["src/tests/assembly-stream/$file"] = $hash
}
$sdk = dotnet --version
$definition = @($revision,$sdk,$Version) + @($inputs.Values | Sort-Object) +
    @((Get-FileHash $PSCommandPath).Hash, (Get-FileHash "$PSScriptRoot/PlayerProbe.cs").Hash,
      (Get-FileHash "$PSScriptRoot/../CoreClrOracle/WindRunner.cs.txt").Hash)
$key = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes(($definition -join "`n"))))
$cache = Join-Path $artifacts $key
$lock = [Threading.Mutex]::new($false, "WindEngine.StandalonePlayer.$key")
$runner = Join-Path $run 'runner'
function Build-Runner {
    $opts = @('build', "$PSScriptRoot/../CoreClrOracle/WindRunner.csproj", '-c', 'Release', '--artifacts-path', "$run/sdk", '-o', $runner, '-v:q')
    if ($Version) { $opts += "-p:Version=$Version" }
    dotnet @opts
    if ($LASTEXITCODE) { throw 'Could not build standalone adapter writer.' }
}
try {
    try { $null = $lock.WaitOne() } catch [Threading.AbandonedMutexException] {}
    try {
        if (!(Test-Path -LiteralPath "$cache/checksums.txt")) {
            $source = Join-Path $run 'source'
            foreach ($file in $inputs.Keys) {
                $local = Join-Path $source $file
                $null = New-Item -Type Directory -Force (Split-Path $local)
                if (Test-Path -LiteralPath "$upstream/$file") { Copy-Item -LiteralPath "$upstream/$file" -Destination $local }
                else { Invoke-WebRequest "https://raw.githubusercontent.com/focus-creative-games/leanclr/$revision/$file" -OutFile $local }
                if ((Get-FileHash $local).Hash -ne $inputs[$file]) { throw "Unexpected pinned input $file" }
            }
            # The upstream stream fixture builder writes generated code and PDBs below its own root.
            '<Project />' | Set-Content "$source/Directory.Build.props"
            '<Project />' | Set-Content "$source/Directory.Build.targets"
            $bundle = (New-Item -Type Directory -Force "$run/bundle").FullName
            Copy-Item "$source/LICENSE" "$bundle/LeanCLR-LICENSE.txt"
            foreach ($project in 'reflection-metadata/ReflectionMetadataTests', 'struct-marshal/StructMarshalTests') {
                $name = Split-Path $project -Leaf
                dotnet build "$source/src/tests/$project.csproj" -c Release --artifacts-path "$run/build/$name" -o "$run/guests/$name" -v:q
                if ($LASTEXITCODE) { throw "Could not build $name" }
                Copy-Item "$run/guests/$name/$name.dll" $bundle
            }
            $stream = "$source/out/assembly-stream"
            & "$source/src/tests/assembly-stream/build-fixtures.ps1" -OutputDir $stream
            Copy-Item "$stream/managed/AssemblyStreamTests.dll","$stream/fixture/StreamFixture.dll" -Destination $bundle
            Build-Runner
            dotnet "$runner/WindRunner.dll" --stage-standalone-player $bundle
            if ($LASTEXITCODE) { throw 'Could not write standalone player manifest.' }
            $names = @($assets) + @('cases.tsv','LeanCLR-LICENSE.txt')
            $rows = foreach ($name in $names) { (Get-FileHash "$bundle/$name").Hash + ' ' + $name }
            $rows | Set-Content "$bundle/checksums.txt" -Encoding utf8NoBOM
            [IO.Directory]::Move($bundle, $cache)
        }
    } finally { $lock.ReleaseMutex() }
} finally { $lock.Dispose() }
foreach ($line in Get-Content "$cache/checksums.txt") {
    $hash, $name = $line -split ' ', 2
    Copy-Item -LiteralPath "$cache/$name" -Destination "$stage/$name" -Force
    if ((Get-FileHash "$stage/$name").Hash -ne $hash) { throw "Standalone player image changed: $name" }
}
Write-Output ("Standalone manifest SHA-256 = " + (Get-FileHash "$stage/cases.tsv").Hash)
if ($VerifyManaged) {
    if (!(Test-Path "$runner/WindRunner.dll")) { Build-Runner }
    dotnet "$runner/WindRunner.dll" --replay-standalone-player $stage
    if ($LASTEXITCODE) { throw 'Managed standalone player replay failed.' }
}
