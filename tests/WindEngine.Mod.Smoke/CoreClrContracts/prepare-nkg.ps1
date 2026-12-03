param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference = 'Stop'
$revision = '45c5ee75fec8dbeddaf2c617f7fcdecd90aa0329'
$odin = '3fcb31b9f75247404967c829c905dd8784d678db'
$checkout = Join-Path $Root 'nkg-sync'
if (!(Test-Path (Join-Path $checkout '.git'))) {
    git init -q $checkout
    if ($LASTEXITCODE) { throw 'Could not initialize the NKG source cache.' }
    git -C $checkout remote add origin https://github.com/NKG-Studio/NKGGameFramework.git
    git -C $checkout fetch -q --filter=blob:none --depth=1 origin $revision
    if ($LASTEXITCODE) { throw 'Could not fetch the pinned NKG fixture.' }
    git -C $checkout sparse-checkout init --cone
    git -C $checkout sparse-checkout set src samples/NKGGameFramework.Sampler samples/NKGGameFramework.GodotPlaneSample externals
    git -C $checkout checkout -q --detach $revision
}
if ((git -C $checkout rev-parse HEAD) -ne $revision) { throw "Expected NKG fixture $revision at $checkout" }
git -C $checkout submodule update --init --depth=1 --filter=blob:none -- externals/odin-serializer
if ($LASTEXITCODE -or (git -C "$checkout/externals/odin-serializer" rev-parse HEAD) -ne $odin) { throw 'Odin source revision mismatch.' }
foreach ($projectRoot in @($checkout, "$checkout/externals/odin-serializer")) {
    git -C $projectRoot diff --quiet HEAD --
    if ($LASTEXITCODE) { throw "The pinned workload source has local edits at $projectRoot" }
}
$destination = Join-Path $Root 'NkgDependencies'
$null = New-Item -ItemType Directory -Force $destination
foreach ($project in @('NKGGameFramework.Sampler', 'NKGGameFramework.GodotPlaneSample')) {
    $sample = Join-Path $checkout "samples/$project"
    dotnet build (Join-Path $sample "$project.csproj") -c Release --nologo -v:q
    if ($LASTEXITCODE) { throw "Could not build NKG sample $project" }
    foreach ($dll in Get-ChildItem "$sample/bin/Release/net10.0/*.dll") {
        Copy-Item -LiteralPath $dll.FullName -Destination $destination -Force
    }
}
