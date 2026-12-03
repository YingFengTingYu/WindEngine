param([string]$ReferenceDirectory, [string]$PublishedSite, [string]$OutputDirectory, [int]$BatchSize = 32, [int]$Workers = 2, [string]$RetryJournal,
    [string]$AdapterTemplate)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$ReferenceDirectory) { $ReferenceDirectory = Join-Path $repo 'artifacts/mod-conformance-final/default/CoreTests' }
if (!$PublishedSite) { $PublishedSite = Join-Path $PSScriptRoot '../Web/bin/Release/site' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/browser-coretests' }
$null = New-Item -ItemType Directory -Force $OutputDirectory
$prepare = @($ReferenceDirectory, $PublishedSite, $OutputDirectory)
if ($AdapterTemplate) { $prepare += $AdapterTemplate }
dotnet run -c Release --project (Join-Path $PSScriptRoot 'Prepare/Prepare.csproj') -- @prepare
if ($LASTEXITCODE) { throw 'Preparing the reference DLLs and adapters failed.' }
$options = @($PublishedSite, $OutputDirectory, $BatchSize, $Workers)
if ($RetryJournal) { $options += $RetryJournal }
node (Join-Path $PSScriptRoot 'run.mjs') @options
if ($LASTEXITCODE) { throw "See the per-case journal in $OutputDirectory." }
