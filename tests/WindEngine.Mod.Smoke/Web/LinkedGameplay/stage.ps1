#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string]$FixtureDirectory,
    [Parameter(Mandatory)][string]$WindRunner,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string[]]$TupleCaseDirectories,
    [string[]]$AdditionalCases,
    [switch]$IncludeWideLayout,
    [string]$WindowsReceipt
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$output = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$fixtures = Get-Content -Raw -LiteralPath (Join-Path $FixtureDirectory 'fixtures.json') | ConvertFrom-Json -AsHashtable
. (Join-Path $PSScriptRoot '../RuntimeOperations/case-list.ps1')
$linked = [ordered]@{}
if ($WindowsReceipt) {
    $windows = Get-Content -Raw -LiteralPath $WindowsReceipt | ConvertFrom-Json -AsHashtable
    if ($windows.passed -ne $true -or !$windows.rejectedReloads -or $windows.sdkManifestSha256 -cnotmatch '^[0-9A-F]{64}$') {
        throw 'The Windows receipt must include successful hot-reload recovery and a frozen SDK hash.'
    }
    $linked.windowsSdkManifestSha256 = $windows.sdkManifestSha256
    $playerScripts = Join-Path (Split-Path $windows.player) 'mods'
    $referenceDirectory = Split-Path -Parent (Resolve-Path -LiteralPath $WindowsReceipt)
    . (Join-Path $PSScriptRoot '../../LinkedModules/CoinGame/read-replay.ps1')
}
function Add-Asset([string]$Source, [string]$Relative, [string]$ExpectedHash) {
    $target = Join-Path $output $Relative
    $digest = (Get-FileHash -LiteralPath $Source).Hash
    if ($ExpectedHash -and $digest -cne $ExpectedHash) { throw "$Source differs from the linked guest receipt." }
    $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
    if ($Source -cne $target) { Copy-Item -LiteralPath $Source -Destination $target -Force }
    [ordered]@{ file = $Relative; sha256 = $digest }
}
if ($WindowsReceipt -and $windows.javascriptReplacementSha256) {
    $linked.javascriptReplacement = Add-Asset (Join-Path $playerScripts 'round-v2.js') 'round-v2.js' $windows.javascriptReplacementSha256
}
$scripts = @(foreach ($file in 'bonus.lua', 'bonus-v2.lua', 'round.js', 'ungranted.js') {
    $directory = if ($WindowsReceipt) { $playerScripts } elseif ($file -eq 'bonus.lua') {
        Join-Path $repo 'samples/Hello/examples/Hello.Mod/mods'
    } else { Join-Path $repo 'samples/Hello/examples/Hello.Mod.Game/mods' }
    Add-Asset (Join-Path $directory $file) $file
})
$guests = [ordered]@{}
foreach ($framework in 'net10.0', 'net11.0') {
    $fixture = $fixtures[$framework]
    $guests[$framework] = [ordered]@{
        assembly = Add-Asset (Join-Path $FixtureDirectory "mods/$framework/$($fixture.entry)") "$framework/$($fixture.entry)" $fixture.manifestSha256
        module = Add-Asset (Join-Path $FixtureDirectory "mods/$framework/$($fixture.module)") "$framework/$($fixture.module)" $fixture.moduleSha256
        bonus = $fixture.bonus
    }
    if ($WindowsReceipt) {
        $guest = $guests[$framework]
        $tested = $windows.fixtures[$framework]
        if ($guest.assembly.sha256 -cne $tested.coinManifestSha256 -or $guest.module.sha256 -cne $tested.coinModuleSha256 -or
            $tested.rejectedManifestSha256 -cnotmatch '^[0-9A-F]{64}$') { throw "$framework differs from the Windows replay fixtures." }
        $rejected = "rejected/$framework/$($fixture.entry)"
        $guest.rejectedManifest = Add-Asset (Join-Path $FixtureDirectory "mods/$rejected") $rejected $tested.rejectedManifestSha256
        foreach ($run in 'coins', 'rejectedReloads') {
            $reference = $windows[$run][$framework]
            if (!$reference.matched) { throw "The Windows $framework $run replay failed." }
            $log = Join-Path $referenceDirectory (Split-Path -Leaf $reference.stdout)
            $recovery = $run -eq 'rejectedReloads'
            $replay = Read-CoinGameReplay (Get-Content -LiteralPath $log) $framework -CheckRejectedReloads:$recovery `
                -CheckJavaScriptReload:($recovery -and $linked.javascriptReplacement)
            if (!$replay.matched -or (28 + $guest.bonus) -ne $replay.firstAward) { throw "Unexpected Windows score transcript or bonus for $log." }
            $guest[$run] = Add-Asset $log "reference/$framework/$run.txt"
        }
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
$layoutSources = @((Join-Path $PSScriptRoot 'TupleLayout.cs'))
if ($IncludeWideLayout) { $layoutSources += Join-Path $PSScriptRoot '../../LinkedModules/WideTupleLayout.cs' }
dotnet $csc /nologo /noconfig /nostdlib /unsafe /deterministic /optimize+ /target:library @references "/out:$layout" @layoutSources
if ($LASTEXITCODE) { throw 'The external tuple layout fixture did not compile.' }
dotnet $WindRunner --emit-adapter $layout TupleLayout Observe $adapter
if ($LASTEXITCODE) { throw 'The external tuple layout adapter did not compile.' }
$layoutAssets = [ordered]@{
    layoutGuest = Add-Asset $layout 'TupleLayout.dll'
    layoutAdapter = Add-Asset $adapter 'TupleLayout.Adapter.dll'
}
if ($IncludeWideLayout) {
    $wideAdapter = Join-Path $output 'WideTupleLayout.Adapter.dll'
    dotnet $WindRunner --emit-adapter $layout WideTupleLayout Observe $wideAdapter
    if ($LASTEXITCODE) { throw 'The external wide tuple layout adapter did not compile.' }
    $layoutAssets.wideLayoutAdapter = Add-Asset $wideAdapter 'WideTupleLayout.Adapter.dll'
}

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
$tupleCount = $cases.Count
$additionalLists = @(foreach ($list in $AdditionalCases) {
    $listPath = (Resolve-Path -LiteralPath $list).Path
    $rows = @(Read-ContractCaseList $listPath)
    if (!$rows.Count) { throw "The additional list $listPath has no cases." }
    foreach ($row in $rows) {
        $suite, $selector = $row.name -split '/', 2
        if (!$selector) { $suite, $selector = (Split-Path (Split-Path -Parent $listPath) -Leaf), $row.name }
        $framework = if ($suite -match '-(net1[01]\.0)$') { $Matches[1] }
        $packageFiles = @(foreach ($file in $row.packageFiles) {
            $asset = Add-Asset $file.path "case-assets/$($file.sha256)" $file.sha256
            $asset.packagePath = $file.packagePath
            $asset
        })
        $case = [ordered]@{
            suite = $suite; selector = $selector; targetFramework = $framework
            guest = $packageFiles[0]; packageFiles = $packageFiles
            adapter = Add-Asset $row.adapter.path "case-assets/$($row.adapter.sha256)" $row.adapter.sha256
            expected = Add-Asset $row.expected.path "case-assets/$($row.expected.sha256)" $row.expected.sha256
            profile = $row.profile
        }
        if ($row.frameworkLibrary) {
            $library = $row.frameworkLibrary
            $case.frameworkLibrary = Add-Asset $library.path "case-assets/$($library.sha256)" $library.sha256
        }
        $cases += $case
    }
    [ordered]@{ sha256 = (Get-FileHash -LiteralPath $listPath).Hash; caseCount = $rows.Count }
})
[ordered]@{
    cases = $cases
    tupleCaseCount = $tupleCount
    additionalCaseLists = $additionalLists
    linkedGameplay = $linked + [ordered]@{
        scripts = $scripts
        guests = $guests
    } + $layoutAssets
} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $output 'manifest.json') -Encoding utf8
