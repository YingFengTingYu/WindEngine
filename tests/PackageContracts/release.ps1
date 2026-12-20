#requires -Version 7.2
param([Parameter(Mandatory)][string]$Work)
$ErrorActionPreference = 'Stop'
$fixture = Join-Path $Work ('release-' + [guid]::NewGuid().ToString('N'))
$null = New-Item "$fixture/build","$fixture/artifacts/packages","$fixture/remote" -ItemType Directory
$root = Resolve-Path "$PSScriptRoot/../../build"
Copy-Item "$root/resolve-nuget-release.ps1", "$root/publish-nuget.ps1" -Destination "$fixture/build"
function Set-TestVersion([string]$Version) {
    "<Project><PropertyGroup><Version>$Version</Version></PropertyGroup></Project>" |
        Set-Content "$fixture/Directory.Build.props"
}
function Test-Event([string]$Name, $EventData, [string]$Expected) {
    $path = "$fixture/event.json"
    $EventData | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $path
    try { $candidate = & "$fixture/build/resolve-nuget-release.ps1" -EventName $Name -EventPath $path }
    catch {
        if ($Expected -eq 'reject') { return }
        throw
    }
    if ($Expected -eq 'reject' -or $candidate.Publish -ne ($Expected -eq 'publish') -or $candidate.Version -cne ([xml](Get-Content "$fixture/Directory.Build.props" -Raw)).Project.PropertyGroup.Version) {
        throw "Unexpected $Name result for $Expected."
    }
}

$version = '0.1.0-preview.1'
Set-TestVersion $version
$tag = @{ ref = "refs/tags/v$version"; created = $true; deleted = $false }
Test-Event push $tag publish
foreach ($change in @(
    @{ ref = 'refs/tags/v0.1.0' }, @{ ref = 'refs/heads/main' }, @{ created = $false }, @{ deleted = $true }
)) {
    $bad = $tag.Clone()
    foreach ($key in $change.Keys) { $bad[$key] = $change[$key] }
    Test-Event push $bad reject
}
$manual = @{ ref = 'refs/heads/main'; inputs = @{ version = $version; publish = 'false' } }
Test-Event workflow_dispatch $manual verify
$manual.inputs.publish = 'true'
Test-Event workflow_dispatch $manual publish
$manual.ref = 'refs/heads/topic'
Test-Event workflow_dispatch $manual reject
$manual.ref = 'refs/heads/main'
$manual.inputs.version = '0.1.0-dev.100'
Test-Event workflow_dispatch $manual reject
Set-TestVersion $manual.inputs.version
Test-Event workflow_dispatch $manual reject
$tag.ref = "refs/tags/v$($manual.inputs.version)"
Test-Event push $tag reject
$manual.inputs.publish = 'false'
Test-Event workflow_dispatch $manual verify
$tag.ref = 'refs/tags/v0.1.0'
Set-TestVersion '0.1.0'
Test-Event push $tag publish
Write-Output 'PASS tag, branch, manual build and development version gates.'

# Run the real upload loop with local package fixtures and no network or credentials.
Set-TestVersion $version
function New-TestPackage([string]$Name, [string]$Content, [switch]$Signed) {
    $zip = [IO.Compression.ZipFile]::Open($Name, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $writer = [IO.StreamWriter]::new($zip.CreateEntry('lib/test.dll').Open())
        try { $writer.Write($Content) } finally { $writer.Dispose() }
        if ($Signed) { [void]$zip.CreateEntry('.signature.p7s') }
    } finally { $zip.Dispose() }
}
$first = "WindEngine.$version.nupkg"
$second = "WindEngine.Testing.$version.nupkg"
New-TestPackage "$fixture/artifacts/packages/$first" 'core'
New-TestPackage "$fixture/artifacts/packages/$second" 'testing'
New-TestPackage "$fixture/remote/$second" 'testing' -Signed

$uploads = [Collections.Generic.List[string]]::new()
function Invoke-RestMethod {
    param($Uri, [switch]$SkipHttpErrorCheck, $StatusCodeVariable, $TimeoutSec)
    if ($Uri -ceq 'https://api.nuget.org/v3-flatcontainer/windengine.testing/index.json') {
        Set-Variable -Scope 1 -Name $StatusCodeVariable -Value 200
        return @{ versions = @($version) }
    }
    Set-Variable -Scope 1 -Name $StatusCodeVariable -Value 404
}
function Invoke-WebRequest {
    param($Uri, $OutFile)
    if ($Uri -cne "https://api.nuget.org/v3-flatcontainer/windengine.testing/$version/$($second.ToLowerInvariant())") {
        throw 'Unexpected package URL.'
    }
    Copy-Item -LiteralPath "$fixture/remote/$second" -Destination $OutFile -Force
}
function dotnet {
    if ($args[0] -ne 'nuget' -or $args[1] -ne 'push') { throw 'Unexpected command.' }
    $uploads.Add([IO.Path]::GetFileName($args[2]))
    Set-Variable -Scope 1 -Name LASTEXITCODE -Value 0
}
$previousKey = $env:NUGET_API_KEY
$previousTemp = $env:RUNNER_TEMP
try {
    $env:NUGET_API_KEY = 'fixture'
    $env:RUNNER_TEMP = $fixture
    & "$fixture/build/publish-nuget.ps1"
    if ($uploads.Count -ne 1 -or $uploads[0] -cne $first) { throw 'Expected only the missing package.' }
    $uploads.Clear()
    New-TestPackage "$fixture/different.nupkg" 'changed' -Signed
    Copy-Item -LiteralPath "$fixture/different.nupkg" -Destination "$fixture/remote/$second" -Force
    try { & "$fixture/build/publish-nuget.ps1"; throw 'Accepted different contents.' }
    catch {
        if ($_.Exception.Message -notlike 'NuGet already contains different files*') { throw }
    }
    if ($uploads.Count) { throw 'Uploaded a package before resolving a conflict.' }
} finally {
    $env:NUGET_API_KEY = $previousKey
    $env:RUNNER_TEMP = $previousTemp
}
Write-Output 'PASS partial publish, signed duplicate and conflicting payload checks.'
