param([string]$OutputDirectory, [string]$Runner)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/linked-module-globals' }
$output = (New-Item -Type Directory -Force $OutputDirectory).FullName
$ilasm = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/ilasm.exe'
$part = Join-Path $output 'GlobalPart.netmodule'
$sibling = Join-Path $output 'GlobalSibling.netmodule'
$main = Join-Path $output 'GlobalMain.dll'
$desktop = Join-Path $output 'GlobalMain.exe'
$source = Join-Path $output 'Main.il'

function Assemble([string]$Kind, [string]$Image, [string]$Source) {
    $log = "$Image.ilasm.log"
    & $ilasm $Kind "/output:$Image" $Source *> $log
    if ($LASTEXITCODE) { throw "Could not assemble $Source. See $log." }
}

Assemble /dll $part (Join-Path $PSScriptRoot 'Part.il')
Assemble /dll $sibling (Join-Path $PSScriptRoot 'Sibling.il')
$partHash = (Get-FileHash -Algorithm SHA1 $part).Hash -replace '(..)(?!$)', '$1 '
$siblingHash = (Get-FileHash -Algorithm SHA1 $sibling).Hash -replace '(..)(?!$)', '$1 '
(Get-Content (Join-Path $PSScriptRoot 'Main.il') -Raw).Replace('__PART_HASH__', $partHash).Replace('__SIBLING_HASH__', $siblingHash) |
    Set-Content -LiteralPath $source
Assemble /exe $desktop $source
Copy-Item -LiteralPath $desktop -Destination $main

if (!$Runner) {
    $build = Join-Path $output 'source'
    dotnet build (Join-Path $PSScriptRoot '../../CoreClrOracle/WindRunner.csproj') -c Release --artifacts-path $build --nologo -v:q -m:1
    if ($LASTEXITCODE) { throw 'Could not build the WindEngine runner.' }
    $Runner = Join-Path $build 'bin/WindRunner/release/WindRunner.dll'
}

$expected = '3', '11', '3', '27', '6', '7', 'GlobalPart.netmodule', 'GlobalPart.netmodule'
$clr = & $desktop
if ($LASTEXITCODE -or ($clr -join "`n") -cne ($expected -join "`n")) {
    throw "The .NET Framework result differed from the fixture expectation. Observed $clr."
}
$wind = dotnet $Runner $main Probe Execute default $part $sibling --repeat
if ($LASTEXITCODE -or ($wind -join "`n") -cne (($expected + $expected) -join "`n")) {
    throw "The WindEngine result differed from .NET Framework. Observed $wind."
}
Write-Output 'Linked globals matched .NET Framework in two independent WindEngine sessions.'
