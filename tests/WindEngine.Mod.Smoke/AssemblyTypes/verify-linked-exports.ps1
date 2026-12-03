param([string]$OutputDirectory, [string]$Runner)

$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/linked-exports' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
if (!$Runner) {
    $sdk = Join-Path $out 'sdk'
    dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') --artifacts-path $sdk -c Release -m:1 --nologo -v:q
    if ($LASTEXITCODE) { throw 'Interpreter build failed.' }
    $Runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
}
$Runner = (Resolve-Path -LiteralPath $Runner).Path
$fixture = Join-Path $PSScriptRoot 'Fixtures/LinkedExports'
$desktop = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
$csc = Join-Path $desktop 'csc.exe'
Push-Location $out
try {
    & $csc /nologo /target:module /out:LinkedExports.netmodule (Join-Path $fixture 'Module.cs')
    if ($LASTEXITCODE) { throw 'Linked module compilation failed.' }
    & (Join-Path $desktop 'ilasm.exe') /nologo /dll /output:LinkedExportsManifest.dll (Join-Path $fixture 'Manifest.il')
    if ($LASTEXITCODE) { throw 'Linked manifest assembly failed.' }
    & $csc /nologo /target:exe /out:LinkedExportsProbe.exe (Join-Path $fixture 'Probe.cs')
    if ($LASTEXITCODE) { throw 'CLR4 probe compilation failed.' }
    & $csc /nologo /target:library /out:LinkedExportsProbe.dll (Join-Path $fixture 'Probe.cs')
    if ($LASTEXITCODE) { throw 'Wind probe compilation failed.' }

    $expected = @(& .\LinkedExportsProbe.exe)
    if ($LASTEXITCODE -or !$expected.Count) { throw 'CLR4 probe failed.' }
    $expected | Set-Content -Encoding utf8 'linked-exports.clr.log'
    $actual = @(dotnet $Runner LinkedExportsProbe.dll LinkedExportsProbe Inspect default LinkedExportsManifest.dll LinkedExports.netmodule)
    if ($LASTEXITCODE) { throw 'Wind probe failed.' }
    $actual | Set-Content -Encoding utf8 'linked-exports.wind.log'
    if (($expected -join "`n") -cne ($actual -join "`n")) { throw "Linked export observations differ. See $out." }
    Write-Output "Matched $($expected.Count) linked export observations against CLR4."
}
finally {
    Pop-Location
}
