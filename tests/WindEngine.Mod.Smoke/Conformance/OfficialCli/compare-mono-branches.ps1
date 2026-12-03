param([string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/leanclr-conformance/mono-full-49e4dae' }
$output = [IO.Path]::GetFullPath($OutputDirectory)
$null = New-Item -ItemType Directory -Force -Path $output
$objects = Join-Path $output 'trees.git'
$url = 'https://github.com/focus-creative-games/leanclr.git'
$minimal = '71e023be66f17e98f649c5316903b861a5f852bd'
$full = '49e4daefab2afd9629fe7987d34ed7bc53eda596'

if (!(Test-Path -LiteralPath $objects)) {
    git init --bare --quiet $objects
    if ($LASTEXITCODE) { throw 'Git init failed.' }
}
$missing = @()
foreach ($item in @(@($minimal, 'minimal'), @($full, 'full'))) {
    git -C $objects cat-file -e "$($item[0])^{commit}" 2>$null
    if ($LASTEXITCODE) { $missing += "$($item[0]):refs/upstream/$($item[1])" }
}
if ($missing.Count) {
    git -C $objects -c protocol.version=2 fetch --no-tags --depth=1 --filter=blob:none $url @missing
    if ($LASTEXITCODE) { throw 'Fetching pinned commit and tree objects failed.' }
}
function Read-Tree([string]$Commit) {
    $files = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    $trees = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    $rows = @(git -C $objects -c core.quotepath=false ls-tree -r -t $Commit)
    if ($LASTEXITCODE -or !$rows.Count) { throw "Cannot read tree $Commit." }
    foreach ($row in $rows) {
        if ($row -notmatch '^([0-7]{6}) (tree|blob) ([a-f0-9]{40})\t(.+)$') { throw "Unexpected Git tree entry $row." }
        if ($Matches[2] -eq 'tree') { $trees.Add($Matches[4], $Matches[3]) }
        else { $files.Add($Matches[4], "$($Matches[1]) $($Matches[3])") }
    }
    [pscustomobject]@{ Files = $files; Trees = $trees }
}
$a = Read-Tree $minimal
$b = Read-Tree $full
$paths = [Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
$paths.UnionWith($a.Files.Keys)
$paths.UnionWith($b.Files.Keys)
$entries = foreach ($path in $paths) {
    $before = $a.Files[$path]
    $after = $b.Files[$path]
    $change = if (!$before) { 'added' } elseif (!$after) { 'removed' } elseif ($before -cne $after) { 'changed' } else { 'identical' }
    [pscustomobject][ordered]@{ path = $path; minimal = $before; full = $after; status = $change }
}
$entries | Export-Csv -NoTypeInformation -Delimiter "`t" -Encoding utf8 -LiteralPath (Join-Path $output 'all-files.tsv')
$testFiles = @($entries | Where-Object { $_.path.StartsWith('src/tests/', [StringComparison]::Ordinal) })
$testFiles | Export-Csv -NoTypeInformation -Delimiter "`t" -Encoding utf8 -LiteralPath (Join-Path $output 'test-files.tsv')
$scopes = [ordered]@{}
foreach ($scope in @('src/tests','src/tests/managed','src/tests/managed/CoreTests','src/tests/managed/CorlibTests',
                     'src/tests/managed/AotTests','src/tests/managed/ILTests','src/tests/managed/SharedTests','src/tests/managed/Common',
                     'src/tests/managed/GenericAotArguments','src/tests/managed/RunTests','src/tests/managed/GcTests','src/tests/calli',
                     'src/tests/runtime-regressions','src/tests/console-output','src/runtime/interp','src/runtime/host',
                     'src/runtime/platform','src/libraries/mono-4.5','src/tools/leanrun')) {
    $subset = @($entries | Where-Object { $_.path.StartsWith($scope + '/', [StringComparison]::Ordinal) })
    $scopes[$scope] = [ordered]@{ minimalTree = $a.Trees[$scope]; fullTree = $b.Trees[$scope]; files = $subset.Count
        identical = @($subset | Where-Object status -eq identical).Count }
}
$changed = @($entries | Where-Object status -ne identical)
$result = [ordered]@{ minimal = $minimal; full = $full; minimalFiles = $a.Files.Count; fullFiles = $b.Files.Count
    identicalFiles = @($entries | Where-Object status -eq identical).Count; differences = $changed; scopes = $scopes }
$result | ConvertTo-Json -Depth 6 | Set-Content -Encoding utf8 -LiteralPath (Join-Path $output 'summary.json')

# Download just the differing file from each pinned tree and verify the bytes against its Git blob.
foreach ($id in @($minimal,$full)) {
    $file = Join-Path $output "CMakeLists.$id.txt"
    $expected = if ($id -eq $minimal) { $a.Files['src/runtime/CMakeLists.txt'].Split(' ')[1] } else { $b.Files['src/runtime/CMakeLists.txt'].Split(' ')[1] }
    if (!(Test-Path -LiteralPath $file)) {
        Invoke-WebRequest "https://raw.githubusercontent.com/focus-creative-games/leanclr/$id/src/runtime/CMakeLists.txt" -OutFile $file
    }
    $hash = git hash-object --no-filters $file
    if ($LASTEXITCODE -or $hash -ne $expected) { throw "Unexpected CMakeLists.txt blob for $id." }
}
$patch = @(git diff --no-index --ignore-cr-at-eol (Join-Path $output "CMakeLists.$minimal.txt") (Join-Path $output "CMakeLists.$full.txt"))
if ($LASTEXITCODE -gt 1) { throw 'CMake diff failed.' }
$patch | Set-Content -Encoding utf8 -LiteralPath (Join-Path $output 'runtime-cmake.diff')
Write-Host "$($result.identicalFiles) identical files; $($changed.Count) different; $($scopes['src/tests'].identical) identical tests-tree files."
