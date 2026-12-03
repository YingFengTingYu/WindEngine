param([switch]$CompareLeanClr, [switch]$IncludeRuntimeFixtures, [string]$OutputDirectory, [string]$Filter = '', [string]$DotNetHost, [switch]$ExtendedBudget, [switch]$Check)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
$revision = '9a8ce810b75da72cc0c0e55c2c21480f9287c64c'
$cache = Join-Path $repo 'artifacts/standalone-contracts'
$upstream = Join-Path $repo "artifacts/coreclr-contracts/archives/leanclr-$revision"
if (!$OutputDirectory) {
    $name = if ($Filter) { 'filtered-' + ($Filter -replace '[^\w.-]', '_') } else { 'results' }
    $OutputDirectory = Join-Path $cache $name
}
$output = (New-Item -Type Directory -Force $OutputDirectory).FullName
$source = Join-Path $cache 'source'
foreach ($line in Get-Content (Join-Path $PSScriptRoot 'sources.sha256')) {
    $hash, $name = $line -split ' ', 2
    $file = Join-Path $source $name
    if (!(Test-Path -LiteralPath $file)) {
        $null = New-Item -Type Directory -Force (Split-Path $file)
        if (Test-Path -LiteralPath (Join-Path $upstream $name)) {
            Copy-Item -LiteralPath (Join-Path $upstream $name) -Destination $file
        } else {
            Invoke-WebRequest "https://raw.githubusercontent.com/focus-creative-games/leanclr/$revision/$name" -OutFile $file
        }
    }
    if ((Get-FileHash -LiteralPath $file).Hash -ne $hash) { throw "Unexpected pinned source: $name" }
}
$run = Join-Path $cache ("runs/" + [Guid]::NewGuid().ToString('N'))
foreach ($project in Get-ChildItem "$source/src/tests/*/*.csproj") {
    dotnet build $project.FullName -c Release --artifacts-path (Join-Path $run "sdk/$($project.BaseName)") -o (Join-Path $run "guests/$($project.BaseName)") -v:q --nologo -p:ImportDirectoryBuildProps=false -p:ImportDirectoryBuildTargets=false
    if ($LASTEXITCODE) { throw "Upstream project failed: $project" }
}
if ($IncludeRuntimeFixtures) {
    $fixture = Join-Path $source 'src/tests/runtime-regressions/TypeSystemFixtures.cs'
    dotnet build (Join-Path $PSScriptRoot 'RuntimeTypeContracts/RuntimeTypeContracts.csproj') "-p:TypeSystemFixture=$fixture" --artifacts-path (Join-Path $run 'sdk/types') -o (Join-Path $run 'guests/RuntimeTypeContracts') -c Release --nologo -v:q
    if ($LASTEXITCODE) { throw 'Could not compile the pinned runtime type fixtures.' }
}
$runner = Join-Path $run 'runner'
dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') -c Release -o $runner --artifacts-path (Join-Path $run 'sdk/runner') -v:q --nologo
if ($LASTEXITCODE) { throw 'Wind comparison runner failed to build.' }
$options = @($run, $output)
if ($Filter) { $options += @('--filter', $Filter) }
if ($DotNetHost) { $options += @('--dotnet', $DotNetHost) }
if ($ExtendedBudget -or $Check) { $options += '--extended-budget' }
if ($Check) { $options += '--check' }
if ($CompareLeanClr) {
    $leanrun = Join-Path $repo 'artifacts/coreclr-contracts/archives/coreclr-runner/bin/leanrun.exe'
    $bcl = Join-Path $upstream 'out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0'
    if (!(Test-Path -LiteralPath $leanrun) -or !(Test-Path -LiteralPath "$bcl/System.Private.CoreLib.dll") -or
        (Get-FileHash -LiteralPath "$bcl/System.Private.CoreLib.dll").Hash -ne '5B6700E2802AFDB2CC4863B096760A66442E89FD6EE5EDB718C697AE5CF33DDC') {
        throw 'Prepare the pinned LeanCLR interpreter with CoreClrContracts/legacy-matrix.ps1 -CompareLeanClr.'
    }
    $options += @('--leanrun', $leanrun, '--bcl', $bcl)
}
python (Join-Path $PSScriptRoot 'compare.py') @options
if ($LASTEXITCODE) { throw 'Standalone comparison did not complete.' }
