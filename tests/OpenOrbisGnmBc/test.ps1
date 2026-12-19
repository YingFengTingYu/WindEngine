#requires -Version 7.3
[CmdletBinding()]
param(
    [string] $Port = $env:OPENORBIS_SDK,
    [string] $Emulator = $env:SHADPS4,
    [string] $Output = "$PSScriptRoot/../../artifacts/gnm-bc/$(Get-Date -Format yyyyMMdd-HHmmss-fff)",
    [string] $PackageVersion,
    [switch] $NegativeControl
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (!$Port) { throw 'Supply the OpenOrbis SDK with -Port for the native control and emulator runner.' }
$Port = (Resolve-Path -LiteralPath $Port).Path
$runner = if (Test-Path -LiteralPath "$Port/run-shadps4.ps1") { "$Port/run-shadps4.ps1" }
          else { "$Port/eng/run-shadps4.ps1" }
if (!$Emulator -and (Test-Path -LiteralPath "$Port/openorbis.json")) {
    $Emulator = (Get-Content -LiteralPath "$Port/openorbis.json" -Raw | ConvertFrom-Json).emulator
}
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if (Test-Path -LiteralPath $Output) { throw "Choose a new test output directory: $Output" }
$logs = [IO.Directory]::CreateDirectory("$Output/logs").FullName
$run = @{}
$control = @('-Port', $Port, '-Output', "$Output/native")
if ($Emulator) {
    $run.Emulator = (Resolve-Path -LiteralPath $Emulator).Path
    $control += @('-Emulator', $run.Emulator)
}
if ($NegativeControl) { $control += '-NegativeControl' }

# Keep the native control's full toolchain out of the C# publishing process.
pwsh -NoProfile -NonInteractive -File "$PSScriptRoot/Control/test.ps1" @control
Get-ChildItem -LiteralPath "$Output/native/logs" -File | Copy-Item -Destination $logs

$feed = [IO.Directory]::CreateDirectory("$PSScriptRoot/../../artifacts/packages").FullName
dotnet publish "$PSScriptRoot/OpenOrbisGnmBc.csproj" -p:OpenOrbisFormat=Eboot "-p:ArtifactsPath=$Output/build" -o "$Output/app" |
    Tee-Object -FilePath "$Output/publish.log"
$obj = "$Output/build/obj/OpenOrbisGnmBc/release/openorbis"
if (!(Select-String -LiteralPath "$obj/audit.log" -SimpleMatch 'PASS OpenOrbis ELF, SELF and static Jaguar ISA checks')) {
    throw 'Missing OpenOrbis audit.'
}
Copy-Item -LiteralPath "$obj/audit.log","$obj/bindings.json" -Destination $logs
$run.Eboot = "$Output/app/eboot.bin"
& $runner @run -Readback -Output "$Output/managed" -Expect @(
    'GNM managed BC layout, access restrictions and RGBA upload passed',
    'GNM managed BC loaded 8 reverse-order mip chains',
    'GNM managed BC PASS 8 formats 56 samples 1 flip')
Copy-Item -LiteralPath "$Output/managed/guest.log" -Destination "$logs/managed.log"
Copy-Item -LiteralPath "$Output/managed/result.json" -Destination "$logs/managed.json"

function Read-Samples([string]$Path) {
    Select-String -LiteralPath $Path -Pattern 'GNM BC \S+ \S+ x=\d+ y=\d+ expected=[0-9a-f]{8} actual=[0-9a-f]{8}' |
        ForEach-Object { $_.Matches[0].Value }
}
$native = @(Read-Samples "$logs/control.log")
$managed = @(Read-Samples "$logs/managed.log")
if ($native.Count -ne 56 -or $managed.Count -ne 56 -or (Compare-Object $native $managed -CaseSensitive -SyncWindow 0)) {
    throw 'Native and managed sample sets differ.'
}
$frame = Get-Item -LiteralPath "$Output/managed/user/data/gnm-managed-bc.rgba"
$sha = (Get-FileHash -LiteralPath $frame.FullName).Hash.ToLowerInvariant()
$summary = Get-Content -LiteralPath "$logs/control-summary.json" -Raw | ConvertFrom-Json
if ($frame.Length -ne 1280 * 720 * 4 -or $summary.rgba8Sha256 -ne $sha) {
    throw 'Native and managed frames differ.'
}
if ($NegativeControl) {
    & $runner @run -Output "$Output/disabled" -ExpectedExitCode 2 -Expect 'Pixel bc1 top-left'
    $positive = Get-Content -LiteralPath "$logs/managed.json" -Raw | ConvertFrom-Json
    $negative = Get-Content -LiteralPath "$Output/disabled/result.json" -Raw | ConvertFrom-Json
    if ($positive.imageSha256 -ne $negative.imageSha256 -or !$positive.readback -or $negative.readback) {
        throw 'Expected the same managed program with readback disabled.'
    }
    Copy-Item -LiteralPath "$Output/disabled/guest.log" -Destination "$logs/managed-disabled.log"
    Copy-Item -LiteralPath "$Output/disabled/result.json" -Destination "$logs/managed-disabled.json"
}
& "$PSScriptRoot/../OpenOrbisGnm/convert-readback.ps1" -InputFile $frame.FullName -OutputFile "$logs/frame.png"

& $runner @run -Readback -Output "$Output/limits" -GameArguments @('--limits') -TimeoutSeconds 120 `
    -Expect 'GNM managed BC limits PASS 8 formats 32 samples 1 flip'
Copy-Item -LiteralPath "$Output/limits/guest.log" -Destination "$logs/limits.log"
Copy-Item -LiteralPath "$Output/limits/result.json" -Destination "$logs/limits.json"

if ($PackageVersion) {
    # Consume only the transitive NuGet targets in the template. No source import.
    function Test-RestoredPackage([string]$Id) {
        $package = Get-Item -LiteralPath "$feed/$Id.$PackageVersion.nupkg"
        $assets = Get-Content 'obj/project.assets.json' -Raw | ConvertFrom-Json -AsHashtable
        $hash = [Convert]::FromHexString((Get-FileHash -LiteralPath $package.FullName -Algorithm SHA512).Hash)
        if ($assets.libraries["$Id/$PackageVersion"].sha512 -cne [Convert]::ToBase64String($hash)) {
            throw "The $Id package does not match the local feed. Use a fresh version."
        }
    }
    $consumer = [IO.Directory]::CreateDirectory("$Output/consumer project").FullName
    [xml]$config = Get-Content -LiteralPath "$PSScriptRoot/../../NuGet.Config" -Raw
    $config.SelectSingleNode("//packageSources/add[@key='WindEngine local']").SetAttribute('value', $feed)
    $config.Save("$consumer/NuGet.Config")
    Push-Location -LiteralPath $consumer
    try {
        dotnet new openorbis -n BcGame
        Set-Location BcGame
        dotnet add package WindEngine.Graphics.Gnm --version $PackageVersion
        Copy-Item -LiteralPath "$PSScriptRoot/Program.cs" -Destination 'Program.cs'
        dotnet publish | Tee-Object -FilePath "$Output/package-publish.log"
        Test-RestoredPackage WindEngine.Graphics.Gnm
        $run.Eboot = (Resolve-Path 'bin/Release/net11.0-openorbis/publish/BcGame.pkg').Path
        & $runner @run -Readback -Output "$Output/package" -Expect 'GNM managed BC PASS 8 formats 56 samples 1 flip'
        if ((Get-FileHash "$Output/package/user/data/gnm-managed-bc.rgba").Hash -ne $sha) {
            throw 'The packaged renderer produced a different frame.'
        }
        Copy-Item 'obj/Release/net11.0-openorbis/openorbis/audit.log' "$logs/package-audit.log"
        Copy-Item -LiteralPath "$Output/package/guest.log" -Destination "$logs/package.log"
        Copy-Item -LiteralPath "$Output/package/result.json" -Destination "$logs/package.json"

        # Exercise the public image encoders and build targets separately from the exact block fixtures.
        & "$PSScriptRoot/make-inputs.ps1" -Directory "$consumer/BcGame/inputs"
        dotnet add package WindEngine.Build --version $PackageVersion
        [xml]$project = Get-Content -LiteralPath BcGame.csproj -Raw
        $items = $project.CreateElement('ItemGroup')
        $items.InnerXml = '<WindResource Include="inputs/textures.pack.json" LogicalName="Textures.catalog" />'
        [void]$project.DocumentElement.AppendChild($items)
        $project.Save("$consumer/BcGame/BcGame.csproj")
        dotnet publish -o "$Output/packed-app" | Tee-Object -FilePath "$Output/packed-publish.log"
        Test-RestoredPackage WindEngine.Graphics.Gnm
        Test-RestoredPackage WindEngine.Build
        Select-String -LiteralPath "$Output/packed-publish.log" -SimpleMatch 'Texture encoder for' |
            ForEach-Object { $_.Line.Trim() } | Set-Content -LiteralPath "$logs/encoders.log"
        Copy-Item 'obj/Release/net11.0-openorbis/openorbis/audit.log' "$logs/packed-audit.log"
        $run.Eboot = "$Output/packed-app/BcGame.pkg"
        & $runner @run -Readback -Output "$Output/packed" -GameArguments @('--packed') -Expect 'GNM packed BC PASS 8 formats'
        Copy-Item -LiteralPath "$Output/packed/guest.log" -Destination "$logs/packed.log"
        Copy-Item -LiteralPath "$Output/packed/result.json" -Destination "$logs/packed.json"
    } finally { Pop-Location }
}
[ordered]@{
    formats = $summary.formats
    samplesPerProgram = $managed.Count
    exactPerProgram = $summary.exact
    managedLimitSamples = 32
    nativeAndManagedRgba8Sha256 = $sha
    negativeControl = [bool]$NegativeControl
    checkedPackageVersion = $PackageVersion
    packedFormats = if ($PackageVersion) { 8 } else { 0 }
    hardwareVerified = $false
} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath "$logs/summary.json"
Write-Host "GNM BC passed. Native and C# agree on 56 samples and the entire frame. 32 size checks passed. Logs: $logs"
