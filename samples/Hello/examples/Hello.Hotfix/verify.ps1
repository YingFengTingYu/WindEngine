param([string]$Version)

$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../..'))
if (!$Version) {
    $Version = ([xml](Get-Content -LiteralPath (Join-Path $repo 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
}

$project = Join-Path $PSScriptRoot 'Hello.Hotfix.csproj'
$output = Join-Path $repo ('artifacts/hello-hotfix-' + [Guid]::NewGuid().ToString('N'))
$baseline = Join-Path $output 'baseline'
$published = Join-Path $output 'published'
$releaseInput = Join-Path $output 'release-input'
$release = Join-Path $output 'release-2'
$incomplete = Join-Path $output 'release-3-incomplete'
$profile = Join-Path $output 'profile'
$catalog = 'Hello.Hotfix.catalog'
$packageVersion = "-p:WindEngineVersion=$Version"
New-Item -ItemType Directory -Path $releaseInput, $release, $incomplete | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'assets/update/game.pack.json'), (Join-Path $PSScriptRoot 'assets/update/scenario.json') -Destination $releaseInput

function Invoke-DotNet([string]$Step, [string[]]$Arguments) {
    $log = Join-Path $output "$Step.log"
    dotnet @Arguments *> $log
    if ($LASTEXITCODE -ne 0) {
        Get-Content -LiteralPath $log -Tail 35
        throw "$Step failed. See $log"
    }
}

Invoke-DotNet -Step 'native-publish' -Arguments @('publish', $project, '-c', 'Release', '-r', 'win-x64', '-o', $published,
    $packageVersion, '-p:WindHotfixMode=Baseline', "-p:WindHotfixBaselineDirectory=$baseline")
$exe = Join-Path $published 'Hello.Hotfix.exe'
$originalHash = (Get-FileHash -LiteralPath $exe).Hash

$baselineHash = Join-Path $baseline 'Hello.Hotfix.hash'
$patch = Join-Path $releaseInput 'gameplay.patch'
Invoke-DotNet -Step 'gameplay-patch' -Arguments @('build', $project, '-c', 'Release', '-t:WindHotfixPatch',
    $packageVersion, '-p:HelloHotfixUpdatedRules=true', "-p:WindHotfixBaselineHash=$baselineHash", "-p:WindHotfixPatchFile=$patch")

$packTool = dotnet msbuild $project $packageVersion -getProperty:WindEnginePackDll
if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $packTool -PathType Leaf)) {
    throw 'Could not locate windpack in the restored WindEngine.Build package.'
}
$manifest = Join-Path $releaseInput 'game.pack.json'
Invoke-DotNet -Step 'release-bundle' -Arguments @('exec', $packTool, 'bundle', $manifest, (Join-Path $release $catalog))

# A valid resource bundle with the new scenario but no gameplay patch.
$manifestWithoutPatch = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
$manifestWithoutPatch.resources = @($manifestWithoutPatch.resources | Where-Object id -ne GameplayPatch)
$resourceOnly = Join-Path $releaseInput 'resources-only.pack.json'
$manifestWithoutPatch | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $resourceOnly
Invoke-DotNet -Step 'incomplete-bundle' -Arguments @('exec', $packTool, 'bundle', $resourceOnly, (Join-Path $incomplete $catalog))

function Assert-Launch([string]$Label, [string[]]$Expected, [string[]]$Offer = @(), [string]$Warning = '') {
    $result = @(& $exe $profile @Offer 2>&1 | ForEach-Object { $_.ToString() })
    $exitCode = $LASTEXITCODE
    $played = @($result | Where-Object { $_ -like '* | base=* | score=*' })
    if ($exitCode -ne 0 -or ($played -join "`n") -cne ($Expected -join "`n") -or ($Warning -and !($result -like "$Warning*"))) {
        throw "$Label failed. Expected $($Expected -join ' / '). Got $($result -join ' / ')"
    }
    Write-Host "PASS $Label — $($result -join ' / ')"
}

$builtIn = 'Built-in | Training field | base=39 | score=40'
$updated = 'Release 2 | Festival field | base=50 | score=53'
Assert-Launch -Label 'clean offline install' -Expected $builtIn
Assert-Launch -Label 'unreachable release keeps the built-in pair' -Expected $builtIn -Offer @('2', (Join-Path $output 'missing')) -Warning 'Release 2 unavailable'
Assert-Launch -Label 'gameplay and resources update together in one process' -Expected @($builtIn, $updated) -Offer @('2', $release)
Assert-Launch -Label 'offline restart uses the committed pair' -Expected $updated
Assert-Launch -Label 'missing patch keeps the last good pair' -Expected $updated -Offer @('3', $incomplete) -Warning 'Release 3 unavailable'
Assert-Launch -Label 'offline restart ignores the incomplete candidate' -Expected $updated

if ((Get-FileHash -LiteralPath $exe).Hash -ne $originalHash) {
    throw 'The installed NativeAOT executable changed.'
}
Write-Host "PASS NativeAOT executable SHA-256 unchanged. Outputs: $output"
