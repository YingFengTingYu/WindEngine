$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
$work = New-Item -ItemType Directory -Force (Join-Path $repo 'artifacts/nrbf-contracts')
$compiler = Join-Path $env:windir 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LegacyModel.cs.txt') -Destination (Join-Path $work 'LegacyModel.cs')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'FrameworkOracle.cs.txt') -Destination (Join-Path $work 'FrameworkOracle.cs')
Push-Location $work
try {
    & $compiler /nologo /codepage:65001 /target:library /out:LegacyModel.dll LegacyModel.cs
    if ($LASTEXITCODE) { throw '.NET Framework fixture compile failed.' }
    & $compiler /nologo /codepage:65001 /reference:LegacyModel.dll /out:Oracle.exe FrameworkOracle.cs
    if ($LASTEXITCODE) { throw '.NET Framework oracle compile failed.' }
    & .\Oracle.exe write framework.nrbf
    if ($LASTEXITCODE) { throw '.NET Framework serialization failed.' }
    dotnet run --project $PSScriptRoot -c Release -- $work.FullName
    if ($LASTEXITCODE) { throw 'Interpreted NRBF comparison failed.' }
    & .\Oracle.exe read vm.nrbf
    if ($LASTEXITCODE) { throw '.NET Framework failed to read the VM stream.' }
    Write-Host '.NET Framework read the VM graph with shared strings, aliased dictionaries, a cycle and a transient field.'
} finally { Pop-Location }
