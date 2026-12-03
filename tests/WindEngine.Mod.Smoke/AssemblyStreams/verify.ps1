param([string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
$revision = '9a8ce810b75da72cc0c0e55c2c21480f9287c64c'
$root = Join-Path $repo "artifacts/coreclr-contracts/archives/leanclr-$revision"
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/assembly-streams' }
$out = (New-Item -Type Directory -Path $OutputDirectory -Force).FullName
$workspace = Join-Path $out 'source'
$inputs = Join-Path $workspace 'src/tests/assembly-stream'
$null = New-Item -ItemType Directory -Force $inputs
# Build the exact sources with the installed SDK, independently of the upstream checkout's global.json.
'<Project />' | Set-Content (Join-Path $workspace 'Directory.Build.props')
'<Project />' | Set-Content (Join-Path $workspace 'Directory.Build.targets')
foreach ($line in (Get-Content (Join-Path $PSScriptRoot 'sources.sha256'))) {
    $hash, $path = $line -split ' ', 2
    $origin = Join-Path $root "src/tests/assembly-stream/$path"
    $dest = Join-Path $inputs $path
    $null = New-Item -ItemType Directory -Force (Split-Path $dest)
    Copy-Item $origin $dest -Force
    if ((Get-FileHash $dest).Hash -ne $hash) { throw "Unexpected upstream input $path" }
}
$builder = Join-Path $inputs 'build-fixtures.ps1'
& $builder -OutputDir (Join-Path $workspace 'out/assembly-stream')
dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') --artifacts-path (Join-Path $out 'sdk') -c Release -o (Join-Path $out 'runner') --nologo -v:q
if ($LASTEXITCODE) { throw 'Could not build the Wind runner.' }
$guest = Join-Path $workspace 'out/assembly-stream/managed/AssemblyStreamTests.dll'
$oracle = Join-Path $repo 'artifacts/coreclr-contracts/archives/coreclr-runner/bin/leanrun.exe'
$bcl = Join-Path $root 'out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0'
if ((Get-FileHash "$bcl/System.Private.CoreLib.dll").Hash -ne '5B6700E2802AFDB2CC4863B096760A66442E89FD6EE5EDB718C697AE5CF33DDC') { throw 'Prepare the pinned CoreCLR oracle with CoreClrContracts/legacy-matrix.ps1 -CompareLeanClr.' }
$runner = Join-Path $out 'runner/WindRunner.dll'
$selectors = @(dotnet $runner --selectors $guest AssemblyStreamTests.Program)
if ($LASTEXITCODE -or $selectors.Count -ne 25) { throw "Unexpected upstream selector count $($selectors.Count)." }
Push-Location $workspace
try {
    $rows = foreach ($name in $selectors) {
        $record = [ordered]@{ method=$name }
        foreach ($mode in 'clr','leanclr','wind') {
            $output = switch ($mode) {
                'clr' { dotnet $guest $name 2>&1 }
                'leanclr' { & $oracle -l (Split-Path $guest) -l $bcl -e "AssemblyStreamTests.Program::$name" AssemblyStreamTests 2>&1 }
                'wind' { dotnet $runner $guest AssemblyStreamTests.Program $name streams --resource 'out/assembly-stream/fixture/StreamFixture.dll' --resource 'src/tests/assembly-stream/Program.cs' 2>&1 }
            }
            $record[$mode] = $LASTEXITCODE
            $output | Set-Content (Join-Path $out "$name.$mode.log") -Encoding utf8
        }
        [pscustomobject]$record
    }
} finally { Pop-Location }
$rows | ConvertTo-Json | Set-Content (Join-Path $out 'cases.json') -Encoding utf8
[ordered]@{
    upstream = $revision
    guestSHA256 = (Get-FileHash $guest).Hash
    fixtureSHA256 = (Get-FileHash (Join-Path $workspace 'out/assembly-stream/fixture/StreamFixture.dll')).Hash
    dependencySHA256 = (Get-FileHash (Join-Path $workspace 'out/assembly-stream/fixture/StreamDependency.dll')).Hash
    windSHA256 = (Get-FileHash (Join-Path $out 'runner/WindEngine.Mod.DotNet.dll')).Hash
    leanrunSHA256 = (Get-FileHash $oracle).Hash
    windPassed = @($rows | Where-Object wind -eq 0).Count
    leanclrPassed = @($rows | Where-Object leanclr -eq 0).Count
    desktopPassed = @($rows | Where-Object clr -eq 0).Count
    count = $rows.Count
} | ConvertTo-Json | Set-Content (Join-Path $out 'summary.json') -Encoding utf8
$rows | Format-Table
$unsupported = 'Custom', 'Collectible'
foreach ($row in $rows) {
    $expectLean = $row.method -notin $unsupported
    $expectDesktop = $row.method -ne 'UnsupportedContexts'
    if (($row.leanclr -eq 0) -ne $expectLean -or ($row.wind -eq 0) -ne $expectLean -or ($row.clr -eq 0) -ne $expectDesktop) {
        throw "New assembly stream difference in $($row.method). See $out."
    }
}
$events = Join-Path $out 'events'
dotnet build (Join-Path $PSScriptRoot 'Events/Events.csproj') "-p:FixtureDataFile=$workspace/out/assembly-stream/FixtureData.g.cs" --artifacts-path (Join-Path $out 'events-sdk') -c Release -o $events --nologo -v:q
if ($LASTEXITCODE) { throw 'Assembly event fixture build failed.' }
dotnet "$events/Events.dll"
if ($LASTEXITCODE) { throw 'Desktop assembly event contract failed.' }
dotnet $runner "$events/Events.dll" Program Main streams
if ($LASTEXITCODE) { throw 'Wind assembly event contract failed.' }
