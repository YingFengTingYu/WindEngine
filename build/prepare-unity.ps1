param(
    [string]$GameProject = "$PSScriptRoot/../samples/Hello.Unity/Game/Hello.Unity.Game.csproj",
    [string]$UnityProject = "$PSScriptRoot/../samples/Hello.Unity"
)
$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $GameProject).Path
$project = (Resolve-Path -LiteralPath $UnityProject).Path
if (!(Test-Path -LiteralPath (Join-Path $project 'Assets') -PathType Container)) { throw "Expected a Unity project at $project" }
$data = Join-Path $project 'BuildData'
$plugins = Join-Path $project 'Assets/Plugins/WindEngine'
$stage = Join-Path $data ([Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Force -Path $stage,$plugins
try {
    dotnet publish $game -c Release --output $stage -p:NuGetAudit=false -p:WindEnginePublishContentArchive=false -p:_WindOwnNoticeCopyMode=PreserveNewest --nologo
    if ($LASTEXITCODE) { throw 'Game assembly build failed.' }
    $assets = Join-Path $stage 'wind-assets'
    if (!(Test-Path -LiteralPath (Join-Path $assets 'engine.catalog'))) { throw 'Game output is missing engine.catalog.' }
    $archive = Join-Path $stage 'Game.content'
    dotnet run --project "$PSScriptRoot/../tools/WindEngine.Pack" -c Release -p:NuGetAudit=false -- content $assets $archive
    if ($LASTEXITCODE) { throw 'Content archive build failed.' }
    $loose = Join-Path $data 'wind-assets'
    $null = New-Item -ItemType Directory -Force -Path $loose
    $files = Get-ChildItem -LiteralPath $stage -Filter '*.dll' -File
    foreach ($file in $files) { Copy-Item -LiteralPath $file.FullName -Destination $plugins -Force }
    foreach ($old in (Get-ChildItem -LiteralPath $plugins -Filter '*.dll' -File)) {
        if ($files.Name -notcontains $old.Name) {
            Remove-Item -LiteralPath $old.FullName
            if (Test-Path -LiteralPath "$($old.FullName).meta") { Remove-Item -LiteralPath "$($old.FullName).meta" }
        }
    }
    $content = Get-ChildItem -LiteralPath $assets -File | Where-Object { $_.Extension -in '.catalog','.bundle' }
    foreach ($file in $content) { Copy-Item -LiteralPath $file.FullName -Destination $loose -Force }
    $notices = Join-Path $stage 'licenses'
    if (Test-Path -LiteralPath $notices -PathType Container) {
        Copy-Item -LiteralPath $notices -Destination $data -Recurse -Force
    }
    foreach ($old in (Get-ChildItem -LiteralPath $loose -File)) {
        if ($old.Extension -in '.catalog','.bundle' -and $content.Name -notcontains $old.Name) { Remove-Item -LiteralPath $old.FullName }
    }
    [IO.File]::Move($archive,(Join-Path $data 'Game.content'),$true)
} finally {
    $resolvedStage = (Resolve-Path -LiteralPath $stage).Path
    if ([IO.Path]::GetDirectoryName($resolvedStage) -ne (Resolve-Path -LiteralPath $data).Path) { throw "Unexpected staging directory $resolvedStage" }
    Remove-Item -LiteralPath $resolvedStage -Recurse -Force
}
