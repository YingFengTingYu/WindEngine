param(
    [Parameter(Mandatory)][ValidateSet('win-x64', 'win-x86')][string]$RuntimeIdentifier,
    [Parameter(Mandatory)][string]$PlayerDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$SharedAdapterDirectory,
    [string]$PublishedSite,
    [switch]$ProfileGate,
    [switch]$ManagedOnly,
    [string]$Filter,
    [ValidateSet('Hello.Mod.exe', 'Hello.Mod.Game.exe')][string]$PlayerExecutable
)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
$contracts = Join-Path $repo 'artifacts/coreclr-contracts'
$aggregate = Join-Path $repo 'artifacts/mod-conformance-fourth/modern/aggregate.json'
$work = Join-Path $repo ('artifacts/native-coreclr-replay-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory $work
$scope = Join-Path $work 'entries.tsv'
$entries = @(python (Join-Path $PSScriptRoot '../CoreClrOracle/entry-scope.py') --list)
if ($LASTEXITCODE) { throw 'Unable to verify the pinned upstream selector inventory.' }
[IO.File]::WriteAllLines($scope, [string[]]$entries)

if (!$SharedAdapterDirectory) {
    $SharedAdapterDirectory = Join-Path $work 'shared'
    if (!$PublishedSite) { $PublishedSite = Join-Path $repo 'artifacts/mod-conformance-fourth/browser-coretests-site' }
    $sharedTool = Join-Path $work 'shared-tool'
    dotnet build (Join-Path $PSScriptRoot '../BrowserCoreClrContracts/Prepare') -c Release --artifacts-path (Join-Path $work 'shared-build') -o $sharedTool --nologo -v:q
    if ($LASTEXITCODE) { throw 'Shared adapter generator build failed.' }
    dotnet (Join-Path $sharedTool 'Prepare.dll') $scope $contracts $PublishedSite $SharedAdapterDirectory
    if ($LASTEXITCODE) { throw 'Shared adapter generation failed.' }
}
if ($ProfileGate) {
    $options = @($PlayerDirectory, $RuntimeIdentifier, $SharedAdapterDirectory, $scope, $OutputDirectory)
    if ($ManagedOnly) { $options += '--managed' }
    if ($PlayerExecutable) { $options += @('--executable', $PlayerExecutable) }
    if ($Filter) { throw 'The profile gate requires the complete inventory.' }
    python (Join-Path $PSScriptRoot 'profile-replay.py') @options
    if ($LASTEXITCODE) { throw 'The external CoreCLR profile gate failed. See its per-selector receipts.' }
    return
}
if ($ManagedOnly) { throw '-ManagedOnly applies to -ProfileGate. The score-mod replay uses a published native player.' }
if ($PlayerExecutable) { throw '-PlayerExecutable applies to -ProfileGate.' }
$tool = Join-Path $work 'score-tool'
$data = Join-Path $work 'data'
dotnet build (Join-Path $PSScriptRoot 'Prepare.csproj') -c Release --artifacts-path (Join-Path $work 'score-build') -o $tool --nologo -v:q
if ($LASTEXITCODE) { throw 'Score adapter generator build failed.' }
dotnet (Join-Path $tool 'Prepare.dll') $SharedAdapterDirectory $contracts $aggregate $data
if ($LASTEXITCODE) { throw 'Score adapter generation failed.' }
$arguments = @('--player', $PlayerDirectory, '--rid', $RuntimeIdentifier, '--scope', $scope, '--prepared', $data, '--output', $OutputDirectory)
if ($Filter) { $arguments += @('--filter', $Filter) }
python (Join-Path $PSScriptRoot 'replay.py') @arguments
if ($LASTEXITCODE) { throw 'Incomplete native player replay; see the retained per-entry logs.' }
