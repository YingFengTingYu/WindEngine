#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string]$FixtureDirectory,
    [Parameter(Mandatory)][string]$WindRunner,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string[]]$TupleCaseDirectories
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$output = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$fixtures = Get-Content -Raw -LiteralPath (Join-Path $FixtureDirectory 'fixtures.json') | ConvertFrom-Json -AsHashtable
function Add-Asset([string]$Source, [string]$Relative, [string]$ExpectedHash) {
    $target = Join-Path $output $Relative
    $digest = (Get-FileHash -LiteralPath $Source).Hash
    if ($ExpectedHash -and $digest -cne $ExpectedHash) { throw "$Source differs from the linked guest receipt." }
    $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
    if ($Source -cne $target) { Copy-Item -LiteralPath $Source -Destination $target -Force }
    [ordered]@{ file = $Relative; sha256 = $digest }
}
$scripts = @(
    Add-Asset (Join-Path $repo 'samples/Hello.Mod/mods/bonus.lua') 'bonus.lua'
    foreach ($file in 'bonus-v2.lua', 'round.js', 'ungranted.js') { Add-Asset (Join-Path $repo "samples/Hello.Mod.Game/mods/$file") $file }
)
$guests = [ordered]@{}
foreach ($framework in 'net10.0', 'net11.0') {
    $fixture = $fixtures[$framework]
    $guests[$framework] = [ordered]@{
        assembly = Add-Asset (Join-Path $FixtureDirectory "mods/$framework/$($fixture.entry)") "$framework/$($fixture.entry)" $fixture.manifestSha256
        module = Add-Asset (Join-Path $FixtureDirectory "mods/$framework/$($fixture.module)") "$framework/$($fixture.module)" $fixture.moduleSha256
        bonus = $fixture.bonus
    }
}

$sdkVersion = (dotnet --version).Trim()
$sdkLine = dotnet --list-sdks | Where-Object { $_.StartsWith("$sdkVersion [") } | Select-Object -First 1
if ($sdkLine -notmatch '\[(.+)\]$') { throw "Could not locate SDK $sdkVersion." }
$sdkRoot = $Matches[1]
$csc = Join-Path $sdkRoot "$sdkVersion/Roslyn/bincore/csc.dll"
$refsRoot = Join-Path (Split-Path $sdkRoot) 'packs/Microsoft.NETCore.App.Ref'
$refPack = Get-ChildItem -LiteralPath $refsRoot -Directory -Filter '10.0.*' |
    Where-Object { $_.Name -match '^10\.0\.\d+$' } |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$refPack) { throw 'Install the .NET 10 targeting pack.' }
$references = Get-ChildItem -LiteralPath (Join-Path $refPack.FullName 'ref/net10.0') -Filter '*.dll' |
    ForEach-Object { "/r:$($_.FullName)" }
$layout = Join-Path $output 'TupleLayout.dll'
$adapter = Join-Path $output 'TupleLayout.Adapter.dll'
dotnet $csc /nologo /noconfig /nostdlib /unsafe /deterministic /optimize+ /target:library @references "/out:$layout" (Join-Path $PSScriptRoot 'TupleLayout.cs')
if ($LASTEXITCODE) { throw 'The external tuple layout fixture did not compile.' }
dotnet $WindRunner --emit-adapter $layout TupleLayout Observe $adapter
if ($LASTEXITCODE) { throw 'The external tuple layout adapter did not compile.' }

$selectedCases = @{
    ValueTupleCallbacks = @('BoxedItems', 'TypedFormatting', 'StructuralThrow')
    ValueTupleContracts = @('EqualityAndOrdering', 'DefaultHash', 'RestOperations')
    TupleExtensionContracts = @('AliasedOutputs', 'Deconstruct21', 'ToValueTuple21', 'ToTuple21')
}
$cases = @(foreach ($directory in $TupleCaseDirectories) {
    foreach ($line in (Get-Content -LiteralPath (Join-Path $directory 'cases.tsv'))) {
        $name, $guest, $callback, $profile, $expected = $line -split "`t"
        if ($name -notmatch '^(.+)-(net1[01]\.0)/(\w+)$' -or $Matches[3] -cnotin $selectedCases[$Matches[1]]) { continue }
        $framework = $Matches[2]
        $selector = $Matches[3]
        [ordered]@{
            suite = "$($Matches[1])-$framework"; selector = $selector; targetFramework = $framework
            desktopRuntime = @{ 'net10.0' = '10.0.15'; 'net11.0' = '11.0.0' }[$framework]
            guest = Add-Asset (Join-Path $directory $guest) $guest
            adapter = Add-Asset (Join-Path $directory $callback) $callback
            profile = $profile
            expected = Add-Asset (Join-Path $directory $expected) $expected
        }
    }
})
[ordered]@{
    cases = $cases
    linkedGameplay = [ordered]@{
        scripts = $scripts
        guests = $guests
        layoutGuest = Add-Asset $layout 'TupleLayout.dll'
        layoutAdapter = Add-Asset $adapter 'TupleLayout.Adapter.dll'
    }
} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $output 'manifest.json') -Encoding utf8
