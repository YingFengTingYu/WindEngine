param(
    [string]$WinX64PlayerDirectory,
    [string]$WinX86PlayerDirectory,
    [string]$WebSiteDirectory,
    [string]$ModSdkVersion,
    [string]$ModSdkAssembly,
    [string]$NuGetSource,
    [string]$BaselineReport,
    [string]$OutputDirectory,
    [ValidateSet('net10.0', 'net11.0')]
    [string]$GuestTargetFramework = 'net10.0'
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
$original = Join-Path $repo 'artifacts/mod-game-native'

$defaultReport = Join-Path $original 'targets.json'
if (!$BaselineReport -and !$WinX64PlayerDirectory -and !$WinX86PlayerDirectory -and !$WebSiteDirectory -and
    (Test-Path -LiteralPath $defaultReport -PathType Leaf)) {
    $BaselineReport = $defaultReport
}
$expectedFrames = @(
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
$recordedHashes = @{}
if ($BaselineReport) {
    $baseline = Get-Content -Raw -LiteralPath $BaselineReport | ConvertFrom-Json
    foreach ($target in 'win-x64', 'win-x86', 'browser-wasm') {
        $recordedHashes[$target] = ($baseline.targets | Where-Object target -eq $target).playerSha256
        if ($recordedHashes[$target] -notmatch '^[0-9a-f]{64}$') {
            throw "The baseline report does not contain a SHA-256 hash for $target."
        }
    }
    if (($baseline.frames -join "`n") -cne ($expectedFrames -join "`n")) {
        throw 'The baseline report frames differ from the expected game scenario.'
    }
    if (!$ModSdkVersion -and !$ModSdkAssembly) { $ModSdkVersion = $baseline.package }
}
if ($ModSdkVersion -and $ModSdkAssembly) { throw 'Specify either -ModSdkVersion or -ModSdkAssembly.' }
if (!$ModSdkVersion -and !$ModSdkAssembly) { throw 'Specify -ModSdkVersion or -ModSdkAssembly.' }

$players = [ordered]@{
    'win-x64' = (Resolve-Path -LiteralPath ($WinX64PlayerDirectory ? $WinX64PlayerDirectory : (Join-Path $original 'win-x64/player'))).Path
    'win-x86' = (Resolve-Path -LiteralPath ($WinX86PlayerDirectory ? $WinX86PlayerDirectory : (Join-Path $original 'win-x86/player'))).Path
}
$site = (Resolve-Path -LiteralPath ($WebSiteDirectory ? $WebSiteDirectory : (Join-Path $PSScriptRoot '../Web/bin/Release/site'))).Path
if (!$OutputDirectory) {
    $outputName = if ($GuestTargetFramework -eq 'net10.0') {
        'native-exception-dispatch'
    } else {
        "native-exception-dispatch-$GuestTargetFramework"
    }
    $OutputDirectory = Join-Path $repo "artifacts/$outputName"
}
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$outputPrefix = [IO.Path]::TrimEndingDirectorySeparator($output) + [IO.Path]::DirectorySeparatorChar
foreach ($inputPath in @($players.Values) + @($site)) {
    $inputPrefix = [IO.Path]::TrimEndingDirectorySeparator($inputPath) + [IO.Path]::DirectorySeparatorChar
    if ($outputPrefix.StartsWith($inputPrefix, [StringComparison]::OrdinalIgnoreCase) -or
        $inputPrefix.StartsWith($outputPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Choose a separate output directory for the evidence and staged players.'
    }
}
$output = [IO.Directory]::CreateDirectory($output).FullName

$sdkArguments = @(
    if ($ModSdkAssembly) {
        "-p:ModSdkAssembly=$((Resolve-Path -LiteralPath $ModSdkAssembly).Path)"
    } else {
        "-p:ModSdkVersion=$ModSdkVersion"
        if ($NuGetSource) { '--source'; $NuGetSource }
    }
)
dotnet build (Join-Path $PSScriptRoot 'CSharpAwards.csproj') --artifacts-path (Join-Path $output 'sdk') -c Release --nologo -v:q "-p:GuestTargetFramework=$GuestTargetFramework" @sdkArguments |
    Tee-Object -FilePath (Join-Path $output 'build.log')
if ($LASTEXITCODE) { throw 'Building the guest failed.' }
$guest = Join-Path $output 'sdk/bin/CSharpAwards/release/CSharpAwards.dll'
$guestHash = (Get-FileHash -LiteralPath $guest).Hash
$guestPe = [System.Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($guest))
try {
    $metadata = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($guestPe)
    $runtimeVersion = foreach ($handle in $metadata.AssemblyReferences) {
        $reference = $metadata.GetAssemblyReference($handle)
        if ($metadata.GetString($reference.Name) -eq 'System.Runtime') {
            $reference.Version.ToString()
        }
    }
    $targetFramework = foreach ($handle in $metadata.GetAssemblyDefinition().GetCustomAttributes()) {
        $attribute = $metadata.GetCustomAttribute($handle)
        if ($attribute.Constructor.Kind -ne 'MemberReference') { continue }
        $constructor = $metadata.GetMemberReference([System.Reflection.Metadata.MemberReferenceHandle]$attribute.Constructor)
        if ($constructor.Parent.Kind -ne 'TypeReference') { continue }
        $type = $metadata.GetTypeReference([System.Reflection.Metadata.TypeReferenceHandle]$constructor.Parent)
        if ($metadata.GetString($type.Namespace) -eq 'System.Runtime.Versioning' -and
            $metadata.GetString($type.Name) -eq 'TargetFrameworkAttribute') {
            $value = $metadata.GetBlobReader($attribute.Value)
            if ($value.ReadUInt16() -ne 1) { throw 'Invalid target framework attribute.' }
            $value.ReadSerializedString()
        }
    }
}
finally {
    $guestPe.Dispose()
}
$frameworkVersion = $GuestTargetFramework.Substring(3)
if ($targetFramework -cne ".NETCoreApp,Version=v$frameworkVersion" -or $runtimeVersion -cne "$frameworkVersion.0.0") {
    throw "Unexpected guest PE metadata for $GuestTargetFramework."
}

$cases = [ordered]@{ Run = 'run'; TaskTrace = 'tasks'; NestedRethrow = 'rethrow'; SetTrace = 'set' }
$oracle = @{}
$observationCount = 0
foreach ($name in $cases.Keys) {
    $lines = @(dotnet $guest $cases[$name])
    if ($LASTEXITCODE -or !$lines.Count) { throw "Collecting the CLR oracle for $name failed." }
    $lines | Set-Content -Encoding utf8 -LiteralPath (Join-Path $output "$name.clr.log")
    $oracle[$name] = $lines -join "`n"
    $observationCount += $lines.Count
}
$expectedActual = "Actual:`n$($oracle.Run)`nTaskTrace:`n$($oracle.TaskTrace)`n" +
    "NestedRethrow:`n$($oracle.NestedRethrow)`nSetTrace:`n$($oracle.SetTrace)"
$results = @()
foreach ($rid in $players.Keys) {
    $player = $players[$rid]
    $sourceImage = Join-Path $player 'Hello.Mod.Game.exe'
    $playerHash = (Get-FileHash -LiteralPath $sourceImage).Hash
    if ($BaselineReport -and $playerHash -ine $recordedHashes[$rid]) {
        throw "$rid player differs from the recorded publish."
    }
    $expectedMachine = if ($rid -eq 'win-x64') { 'Amd64' } else { 'I386' }
    $pe = [System.Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead($sourceImage))
    try {
        if ($pe.PEHeaders.CoffHeader.Machine -ne $expectedMachine -or $pe.PEHeaders.CorHeader) {
            throw "$sourceImage is not a native $rid PE image."
        }
    }
    finally {
        $pe.Dispose()
    }
    $isolated = [IO.Directory]::CreateDirectory((Join-Path $output $rid)).FullName
    Copy-Item -Path (Join-Path $player '*') -Destination $isolated -Recurse -Force
    $image = Join-Path $isolated 'Hello.Mod.Game.exe'
    $injected = Join-Path $isolated 'mods/CSharpAwards/CSharpAwards.dll'
    Copy-Item -LiteralPath $guest -Destination $injected -Force
    if ((Get-FileHash -LiteralPath $image).Hash -cne $playerHash -or
        (Get-FileHash -LiteralPath $injected).Hash -cne $guestHash) {
        throw "$rid isolated player or guest differs."
    }

    Push-Location -LiteralPath $isolated
    try {
        $positive = @(& $image 2>&1)
        $positiveExitCode = $LASTEXITCODE
        $positive | Set-Content -Encoding utf8 -LiteralPath (Join-Path $output "$rid.positive.log")
        $frames = @($positive | Where-Object { $_ -match 'award=' })
        if ($positiveExitCode -or 'PASS WindEngine player Mod game loop' -cnotin $positive -or
            ($frames -join "`n") -cne ($expectedFrames -join "`n")) {
            throw "$rid positive run failed. See $rid.positive.log."
        }

        $lua = Join-Path $isolated 'mods/bonus-v2.lua'
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'negative.lua') -Destination $lua -Force
        try {
            $negative = @(& $image 2>&1)
            $negativeExitCode = $LASTEXITCODE
        }
        finally {
            Copy-Item -LiteralPath (Join-Path $player 'mods/bonus-v2.lua') -Destination $lua -Force
        }
        $negative | Set-Content -Encoding utf8 -LiteralPath (Join-Path $output "$rid.negative.log")
        $negativeFrames = @($negative | Where-Object { $_ -match 'award=' })
        $diagnostic = $negative -join "`n"
        if (!$negativeExitCode -or 'PASS WindEngine player Mod game loop' -cin $negative -or
            ($negativeFrames -join "`n") -cne ($expectedFrames[0..4] -join "`n") -or
            !$diagnostic.Contains('NATIVE_EXCEPTION_DISPATCH_ASSERTION NEGATIVE_CONTROL') -or
            !$diagnostic.Contains("Expected:`nfilter=Reset")) {
            throw "$rid negative control failed. See $rid.negative.log."
        }
    }
    finally {
        Pop-Location
    }
    $results += [ordered]@{
        target = $rid
        playerSha256 = $playerHash
        guestSha256 = $guestHash
        positiveExitCode = $positiveExitCode
        negativeExitCode = $negativeExitCode
        frames = $frames.Count
        negativeFrames = $negativeFrames.Count
    }
    Write-Output "$rid passed the callback and negative control ($($frames.Count) game frames)."
}

node (Join-Path $PSScriptRoot 'run-browser.mjs') $site $output $guest $recordedHashes['browser-wasm']
if ($LASTEXITCODE) { throw 'The browser callback or negative control failed.' }
$results += Get-Content -Raw -LiteralPath (Join-Path $output 'browser-wasm.json') | ConvertFrom-Json -AsHashtable
$browserFrames = Get-Content -LiteralPath (Join-Path $output 'browser-wasm.positive.log') | Where-Object { $_ -match 'award=' }
if (($browserFrames -join "`n") -cne ($expectedFrames -join "`n")) {
    throw 'The browser frames differ from the recorded run.'
}

foreach ($result in $results) {
    $negativeLog = Join-Path $output "$($result.target).negative.log"
    $diagnostic = (Get-Content -LiteralPath $negativeLog) -join "`n"
    if (!$diagnostic.Contains($expectedActual)) {
        throw "$($result.target) guest observations differ from the CLR oracle. See $negativeLog."
    }
    $result.guestTargetFramework = $targetFramework
    $result.guestSystemRuntimeReference = $runtimeVersion
    $result.matchingClrObservations = $observationCount
}
$results | ConvertTo-Json -Depth 4 | Set-Content -Encoding utf8 -LiteralPath (Join-Path $output 'results.json')
