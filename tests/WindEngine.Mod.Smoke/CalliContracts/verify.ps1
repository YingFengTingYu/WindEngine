param()
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
$revision = '71e023be66f17e98f649c5316903b861a5f852bd'
$cache = Join-Path $repo 'artifacts/leanclr-conformance'
$archive = Join-Path $cache 'upstream.zip'
$source = Join-Path $cache "source/leanclr-$revision"
$fixtures = Join-Path $repo 'artifacts/leanclr-calli/net10'
$null = New-Item -Type Directory -Force $cache,$fixtures
if (!(Test-Path $archive)) {
    Invoke-WebRequest "https://codeload.github.com/focus-creative-games/leanclr/zip/$revision" -OutFile $archive
}
if ((Get-FileHash $archive).Hash -ne 'BA4F7CC7F5E7E2AEB0D1176CB02D51928FF4159268468AD59EDF880A08584F3B') {
    throw "Unexpected SHA256 for $archive"
}
if (!(Test-Path $source)) { Expand-Archive $archive (Join-Path $cache 'source') }
$official = Join-Path $source 'src/tests/calli'
dotnet build (Join-Path $official 'CalliTests.csproj') -c Release -o $fixtures --nologo -v:q
if ($LASTEXITCODE) { throw 'Building the upstream CalliTests fixture failed.' }
dotnet run --project (Join-Path $official 'il-fixture/CalliIlFixture.csproj') -c Release -- (Join-Path $fixtures 'CalliTests.dll') (Join-Path $fixtures 'CalliILTests.dll')
if ($LASTEXITCODE) { throw 'Generating the upstream CalliILTests fixture failed.' }
dotnet run --project $PSScriptRoot -c Release -- $fixtures
if ($LASTEXITCODE) { throw 'A managed calli contract failed.' }
