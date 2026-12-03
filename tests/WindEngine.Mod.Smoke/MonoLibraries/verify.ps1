param([string]$OutputDirectory, [string]$Leanrun)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mono-libraries' }
$null = New-Item -ItemType Directory -Force $OutputDirectory
$cache = Join-Path $repo 'artifacts/leanclr-conformance'
$revision = '71e023be66f17e98f649c5316903b861a5f852bd'
$source = Join-Path $cache "source/leanclr-$revision"
$mono = Join-Path $source 'src/libraries/mono-4.5'
if (!(Test-Path -LiteralPath $mono)) {
    $null = New-Item -ItemType Directory -Force $cache
    $archive = Join-Path $cache 'upstream.zip'
    if (!(Test-Path -LiteralPath $archive)) {
        Invoke-WebRequest "https://codeload.github.com/focus-creative-games/leanclr/zip/$revision" -OutFile $archive
    }
    if ((Get-FileHash $archive).Hash -ne 'BA4F7CC7F5E7E2AEB0D1176CB02D51928FF4159268468AD59EDF880A08584F3B') {
        throw 'Unexpected LeanCLR archive hash.'
    }
    Expand-Archive $archive (Join-Path $cache 'source')
}
$hashes = @{
    'mscorlib.dll' = '3BCCAFB30FC465A6DEA281D4849D744CBC487E515EDDCC15F52A35AE8C5DF6CF'
    'System.dll' = '955E6834010673D13F5F22EE4B8E8DD8B457A6B080C62A18F176906644E913F9'
    'System.Core.dll' = '1A734840AB4DEA8494C13A17D4465EF0F2F52402FA3E41F1ABD2E864E0D20F38'
    'System.Numerics.dll' = '5F4E48523422201B261B30208C36E157FF7AF48FA2285682E10F39C92C3B5884'
    'System.Xml.dll' = '47C40EA5CADB8490855A28890D09CC526F74880BE0A433FCEED20DCACD48E21F'
    'Mono.Security.dll' = 'B8D09AF875BCF4BC3375156C1C03BAB3D26C269EADB748A9C5CF86BE645F6DC7'
}
foreach ($name in $hashes.Keys) {
    if ((Get-FileHash (Join-Path $mono $name)).Hash -ne $hashes[$name]) { throw "Unexpected $name hash." }
}
$version = (dotnet --version).Trim()
$bound = dotnet --list-sdks | Where-Object { $_ -match "^$([regex]::Escape($version)) \[" } | Select-Object -First 1
if ($bound -notmatch '\[(.+)\]') { throw "Cannot locate C# compiler for the selected SDK $version." }
$csc = Join-Path $Matches[1] "$version/Roslyn/bincore/csc.dll"
$guest = Join-Path $OutputDirectory 'Guest.dll'
dotnet $csc -nologo -noconfig -nostdlib+ -deterministic+ -optimize+ -target:library "-out:$guest" "-r:$mono/mscorlib.dll" "-r:$mono/System.dll" "-r:$mono/System.Core.dll" "-r:$mono/System.Numerics.dll" "-r:$mono/System.Xml.dll" "-r:$mono/Mono.Security.dll" (Join-Path $PSScriptRoot 'Guest.cs.txt') (Join-Path $PSScriptRoot 'Tuples.cs.txt')
if ($LASTEXITCODE) { throw 'Compiling the Mono-targeted guest failed.' }
dotnet run -c Release --project (Join-Path $PSScriptRoot 'MonoLibraries.csproj') -- $mono $guest
if ($LASTEXITCODE) { throw 'Mono library differential failed.' }
if (!$Leanrun) {
    $cachedRunner = Join-Path $cache 'official-cli/build/bin/leanrun.exe'
    if (Test-Path -LiteralPath $cachedRunner) { $Leanrun = $cachedRunner }
}
if ($Leanrun) {
    $cli = @(& $Leanrun -l $mono -l $OutputDirectory -e 'MonoLibraryReference::Print' Guest)
    if ($LASTEXITCODE) { throw "Original leanrun failed: $($cli -join [Environment]::NewLine)" }
    $report = Get-Content (Join-Path $OutputDirectory 'results.json') -Raw | ConvertFrom-Json
    $values = @{}
    foreach ($case in $report.comparisons | Where-Object { $_.comparedWithLeanrun }) {
        $row = "$($case.method)=$($case.vm)"
        if (@($cli | Where-Object { $_ -ceq $row }).Count -ne 1) { throw "Missing or unequal original CLI result: $row ($cli)" }
        $values[$case.method] = $case.vm
    }
    [pscustomobject]@{ executableSha256 = (Get-FileHash -LiteralPath $Leanrun).Hash; guestSha256 = $report.sha.'Guest.dll'; values = $values } |
        ConvertTo-Json | Set-Content (Join-Path $OutputDirectory 'leanrun-results.json')
    $cli
}
