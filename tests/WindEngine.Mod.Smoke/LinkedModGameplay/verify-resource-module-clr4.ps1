param([string]$OutputDirectory, [string]$Runner, [string]$X86Dotnet, [switch]$ClrOnly)

$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-linked-resource-module-clr4' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$source = Join-Path $PSScriptRoot 'Clr4/ResourceModuleProbe.cs.txt'
$desktop = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
$csc = Join-Path $desktop 'csc.exe'
if (!$ClrOnly) {
    if (!$Runner) {
        $sdk = Join-Path $out 'sdk'
        dotnet build (Join-Path $PSScriptRoot '../CoreClrOracle/WindRunner.csproj') --artifacts-path $sdk -c Release -m:1 --nologo -v:q
        if ($LASTEXITCODE) { throw 'Interpreter build failed.' }
        $Runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
    }
    $Runner = (Resolve-Path -LiteralPath $Runner).Path
    if (!$X86Dotnet) { $X86Dotnet = Join-Path ${env:ProgramFiles(x86)} 'dotnet/dotnet.exe' }
    $X86Dotnet = (Resolve-Path -LiteralPath $X86Dotnet).Path
}

function Invoke-Csc([string[]]$Options) {
    & $csc /nologo @Options $source
    if ($LASTEXITCODE) { throw 'CLR4 fixture compilation failed.' }
}

Push-Location $out
try {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Guest/awards.txt') -Destination 'awards.txt' -Force
    Set-Content -LiteralPath 'other.txt' -Value 'another resource module'
    Invoke-Csc @('/define:LINKED_MODULE', '/target:module', '/out:ResourceModuleCode.netmodule')
    Invoke-Csc @('/define:MANIFEST', '/target:library', '/out:ResourceModuleManifest.dll', '/addmodule:ResourceModuleCode.netmodule',
        '/linkresource:awards.txt,Fixture.Awards', '/linkresource:other.txt,Fixture.Other')
    Invoke-Csc @('/target:library', '/out:ResourceModuleProbe.dll')
    foreach ($architecture in 'x64', 'x86') {
        $exe = "./ResourceModuleProbe.$architecture.exe"
        Invoke-Csc @('/target:exe', "/platform:$architecture", "/out:$exe")
        $expected = @(& $exe)
        if ($LASTEXITCODE) { throw "CLR4 observation failed on $architecture." }
        $bytes = if ($architecture -eq 'x86') { 4 } else { 8 }
        if ($expected[0] -ne "bitness=$bytes") { throw "CLR4 did not run on $architecture." }
        $expected | Set-Content -Encoding utf8 "raw-module.$architecture.clr4.log"
        $expected
        if (!$ClrOnly) {
            $player = if ($architecture -eq 'x86') { $X86Dotnet } else { 'dotnet' }
            $actual = @(& $player $Runner ResourceModuleProbe.dll ResourceModuleProbe Inspect default ResourceModuleManifest.dll ResourceModuleCode.netmodule awards.txt other.txt)
            if ($LASTEXITCODE) { throw "Wind VM observation failed on $architecture." }
            $actual | Set-Content -Encoding utf8 "raw-module.$architecture.wind.log"
            if (($actual -join "`n") -cne ($expected -join "`n")) { throw "Wind VM and CLR4 differ on $architecture." }
            Write-Output "Wind VM and CLR4 matched on $architecture."
        }
    }
} finally {
    Pop-Location
}
