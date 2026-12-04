#Requires -Version 7.4
param([string] $OutputDirectory, [string] $Runner)

$ErrorActionPreference = 'Stop'
$tests = (Resolve-Path "$PSScriptRoot/../../..").Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $tests '../../artifacts/mod-fsharp-coin-contracts' }
$out = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$flags = @('-c', 'Release', '-m:1', '--nologo', '-v:q')
dotnet build "$PSScriptRoot/Contracts.fsproj" --artifacts-path "$out/guests" @flags
if ($LASTEXITCODE) { throw 'Could not compile the F# contracts.' }
if (!$Runner) {
    dotnet build "$tests/CoreClrOracle/WindRunner.csproj" --artifacts-path "$out/runner" @flags
    if ($LASTEXITCODE) { throw 'Could not build the managed mod runner.' }
    $Runner = "$out/runner/bin/WindRunner/release/WindRunner.dll"
}
$Runner = (Resolve-Path -LiteralPath $Runner).Path
$selectors = 'ListIdentity', 'RepeatedValues', 'DecodeCheckpoint'
$rows = @(foreach ($tfm in 'net10.0', 'net11.0') {
    $guest = "$out/guests/bin/Contracts/release_$tfm/Contracts.dll"
    $directory = [IO.Directory]::CreateDirectory("$out/$tfm").FullName
    & "$tests/CoreClrOracle/compare-guest.ps1" -Guest $guest -GuestType CoinContracts -Runner $Runner `
        -Cases $selectors -OutputDirectory $directory | Out-Host
    Copy-Item -LiteralPath $guest -Destination "$directory/Contracts.dll"
    foreach ($selector in $selectors) {
        dotnet $Runner --emit-adapter $guest CoinContracts $selector "$directory/$selector.adapter.dll"
        if ($LASTEXITCODE) { throw "Could not emit the $tfm $selector hook adapter." }
        "CoinContracts-$tfm/$selector`t$tfm/Contracts.dll`t$tfm/$selector.adapter.dll`tdefault`t$tfm/$selector.clr.stdout.log"
    }
})
$rows | Set-Content -LiteralPath "$out/cases.tsv" -Encoding utf8NoBOM
Write-Output "Verified $($rows.Count) F# contracts. The game replay list is $out/cases.tsv."
