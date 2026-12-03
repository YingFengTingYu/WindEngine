param(
    [ValidateSet('net10.0', 'net11.0')][string]$GuestTargetFramework = 'net10.0',
    [string]$OutputDirectory,
    [string]$ModSdkVersion,
    [string]$BaselinePackageVersion,
    [switch]$VerifyManaged
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo "artifacts/assembly-player-replay/$GuestTargetFramework" }
$output = [IO.Directory]::CreateDirectory($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)).FullName
$bundle = [IO.Directory]::CreateDirectory((Join-Path $output 'bundle')).FullName
$dotnet = (Get-Command dotnet).Source
$buildFlags = @('-c', 'Release', '--nologo', '-v:q', '-m:1')
$oracle = Join-Path $PSScriptRoot '../../CoreClrOracle/WindRunner.csproj'

function Build-Guest([string]$Framework, [string]$SdkVersion, [string]$Label = $Framework) {
    $sdk = Join-Path $output "sdk-$Label"
    & $dotnet build (Join-Path $PSScriptRoot 'CSharpAwards.csproj') @buildFlags --artifacts-path $sdk `
        "-p:GuestTargetFramework=$Framework" "-p:ModSdkVersion=$SdkVersion" | Out-Host
    if ($LASTEXITCODE) { throw "Building the $Framework guest failed." }
    Join-Path $sdk 'bin/CSharpAwards/release/CSharpAwards.dll'
}

function Get-ReferenceVersion([string]$Image, [string]$AssemblyName) {
    $pe = [System.Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($Image))
    try {
        $metadata = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        foreach ($handle in $metadata.AssemblyReferences) {
            $reference = $metadata.GetAssemblyReference($handle)
            if ($metadata.GetString($reference.Name) -ceq $AssemblyName) { return $reference.Version.ToString() }
        }
        throw "$Image does not reference $AssemblyName."
    }
    finally { $pe.Dispose() }
}

$guest = Build-Guest $GuestTargetFramework $ModSdkVersion
$systemRuntimeVersion = Get-ReferenceVersion $guest 'System.Runtime'
if ($systemRuntimeVersion -cne "$($GuestTargetFramework.Substring(3)).0.0") {
    throw "The compiled guest references System.Runtime $systemRuntimeVersion for $GuestTargetFramework."
}
Copy-Item -LiteralPath $guest -Destination $bundle -Force
foreach ($name in 'negative.lua', 'browser.html') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $bundle -Force
}

$manifest = [ordered]@{
    guest = 'CSharpAwards.dll'
    guestTargetFramework = $GuestTargetFramework
    guestSystemRuntimeVersion = $systemRuntimeVersion
    guestSha256 = Get-ReplayDigest $guest
    sdkAssemblyVersion = Get-ReferenceVersion $guest 'WindEngine.Mod'
    negativeLua = 'negative.lua'
    negativeLuaSha256 = Get-ReplayDigest (Join-Path $bundle 'negative.lua')
    cases = [ordered]@{ Discovery = 'rules=27'; ArrayType = 'array=29'; FrameworkToken = 'token=17' }
    deniedMetadata = 'resolved=get_ProcessorCount'
    deniedDiagnostic = "Unsupported mod call 'System.Int32 System.Environment::get_ProcessorCount()'"
    semanticIds = @(-6310, -6311)
    semanticResults = @(73, 18)
    passMarker = 'PASS WindEngine player Mod game loop'
    negativeFrameCount = 5
    frames = @(
        'Idle                   award= 0 total=  0 bar= 0px'
        'Base game              award=11 total= 11 bar=11px'
        '+ Lua                  award=14 total= 25 bar=14px'
        '+ JavaScript           award=28 total= 53 bar=28px'
        '+ C# DLL               award=34 total= 87 bar=34px'
        'Reload Lua             award=36 total=123 bar=36px'
        'Unload JavaScript      award=21 total=144 bar=21px'
        'Unload C# DLL          award=15 total=159 bar=15px'
        'Unload Lua             award=11 total=170 bar=11px'
        'Deny ungranted API     award=11 total=170 bar=11px'
        'Resume base game       award=11 total=181 bar=11px'
    )
}
$manifest | ConvertTo-Json -Depth 5 | Set-Content -Encoding utf8 -LiteralPath (Join-Path $bundle 'manifest.json')

if ($VerifyManaged -or $BaselinePackageVersion) {
    $clrGuest = if ($GuestTargetFramework -eq 'net10.0') { $guest } else { Build-Guest 'net10.0' $ModSdkVersion }
    $baselineGuest = if (!$BaselinePackageVersion -or $ModSdkVersion -ceq $BaselinePackageVersion) { $guest } else {
        Build-Guest $GuestTargetFramework $BaselinePackageVersion "baseline-guest-$GuestTargetFramework"
    }
    $runs = [ordered]@{}
    $selectors = @($manifest.cases.Keys) + 'DefaultDenied'
    foreach ($case in $selectors) {
        $clr = Invoke-ReplayProcess $dotnet @($clrGuest, $case) $output (Join-Path $output "clr-$case")
        $expected = if ($case -eq 'DefaultDenied') { "$($manifest.deniedMetadata)`nexecuted" } else { $manifest.cases[$case] }
        if ($clr.exit -ne 0 -or ($clr.lines -join "`n") -cne $expected) { throw "CoreCLR $case differs. See $output/clr-$case.stdout.log." }
    }

    foreach ($flavor in 'source', 'baseline') {
        if (($flavor -eq 'source' -and !$VerifyManaged) -or ($flavor -eq 'baseline' -and !$BaselinePackageVersion)) { continue }
        $sdk = Join-Path $output "sdk-$flavor"
        $version = if ($flavor -eq 'source') { '' } else { $BaselinePackageVersion }
        $runnerFlags = @("-p:ModPackageVersion=$version")
        if ($flavor -eq 'source' -and $ModSdkVersion) { $runnerFlags += "-p:AssemblyVersion=$($manifest.sdkAssemblyVersion)" }
        & $dotnet build $oracle @buildFlags --artifacts-path $sdk @runnerFlags
        if ($LASTEXITCODE) { throw "Building the $flavor Wind runner failed." }
        $runner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
        $caseGuest = if ($flavor -eq 'source') { $guest } else { $baselineGuest }
        $runs[$flavor] = foreach ($case in $selectors) {
            $log = Join-Path $output "$flavor-$case"
            $run = Invoke-ReplayProcess $dotnet @($runner, $caseGuest, 'ReflectionReplay.Cases', $case, 'default') $output $log
            $matches = if ($case -eq 'DefaultDenied') {
                $run.exit -ne 0 -and ($run.lines -join "`n") -ceq $manifest.deniedMetadata -and $run.errorText.Contains($manifest.deniedDiagnostic)
            } else {
                $run.exit -eq 0 -and ($run.lines -join "`n") -ceq $manifest.cases[$case]
            }
            $diagnostic = $run.errorText -split '\r?\n' | Where-Object { $_.TrimStart().StartsWith('--->') } | Select-Object -First 1
            if (!$diagnostic -and $run.errorText) { $diagnostic = ($run.errorText -split '\r?\n')[0] }
            if ($flavor -eq 'source' -and !$matches) { throw "Source runner $case differs. See $log.stderr.log." }
            if ($flavor -eq 'baseline' -and $run.errorText.Contains("Missing package dependency 'WindEngine.Mod,")) {
                throw "The baseline runner and guest reference different SDKs. See $log.stderr.log."
            }
            [pscustomobject]@{ case = $case; exit = $run.exit; matches = $matches; diagnostic = "$diagnostic".Trim() }
        }
    }

    [ordered]@{ guestSha256 = $manifest.guestSha256; target = $GuestTargetFramework; baseline = $BaselinePackageVersion;
        baselineGuestSha256 = if ($BaselinePackageVersion) { Get-ReplayDigest $baselineGuest }; runs = $runs } |
        ConvertTo-Json -Depth 6 | Set-Content -Encoding utf8 -LiteralPath (Join-Path $output 'managed.json')
}

Write-Output "Replay bundle $bundle"
Write-Output "Guest SHA-256 $($manifest.guestSha256)"
