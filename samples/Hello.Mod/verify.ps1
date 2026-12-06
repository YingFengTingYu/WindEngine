param(
    [string]$Version,
    [switch]$ManagedOnly,
    [switch]$IncludeMonoContracts,
    [switch]$IncludeCoreClrContracts,
    [switch]$IncludeExternalCoreClrContracts,
    [switch]$IncludeStandaloneContracts,
    [switch]$FreshPackages,
    [string]$RuntimeIdentifier = [System.Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$runId = [Guid]::NewGuid().ToString('N')
$work = Join-Path $repo "artifacts/hello-mod-$runId"
$feed = New-Item -ItemType Directory -Path (Join-Path $repo 'artifacts/packages') -Force

function Invoke-Dotnet([string[]]$Arguments) {
    if ($Arguments[0] -in 'pack', 'publish', 'build') {
        $Arguments += @('--artifacts-path', (Join-Path $work 'sdk'))
    }
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($Arguments[0]) failed." }
}

if ($FreshPackages) {
    if ($Version) { throw 'Choose either -FreshPackages or an existing -Version.' }
    $Version = "0.0.0-local.g$runId"
} elseif (!$Version) {
    $Version = ([xml](Get-Content -LiteralPath (Join-Path $repo 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
}
Write-Output "Verifying NuGet $Version for $RuntimeIdentifier"
foreach ($project in 'src/mod/WindEngine.Mod', 'tools/WindEngine.Mod.Build',
                     'src/mod/WindEngine.Mod.Lua', 'src/mod/WindEngine.Mod.JavaScript', 'src/mod/WindEngine.Mod.DotNet') {
    $id = Split-Path $project -Leaf
    if (!(Test-Path -LiteralPath (Join-Path $feed "$id.$Version.nupkg"))) {
        if ($id -eq 'WindEngine.Mod.DotNet') { & (Join-Path $repo 'build/pack-managed-il-interpreter.ps1') }
        Invoke-Dotnet @('pack', (Join-Path $repo $project), '-c', 'Release', "-p:Version=$Version", '-o', $feed.FullName)
    }
}
if ($FreshPackages) {
    $luaPackage = [IO.Compression.ZipFile]::OpenRead((Join-Path $feed "WindEngine.Mod.Lua.$Version.nupkg"))
    try {
        $luaAssemblies = @($luaPackage.Entries.FullName | Where-Object { $_ -like '*.dll' })
        if ($luaAssemblies.Count -ne 1 -or $luaAssemblies[0] -ne 'lib/net10.0/WindEngine.Mod.Lua.dll') {
            throw "Expected the Lua backend and runtime in one assembly. Found $($luaAssemblies -join ', ')."
        }
    } finally { $luaPackage.Dispose() }
}
$restore = @("-p:WindEngineVersion=$Version")
$published = Join-Path $work 'player'
$publish = @('publish', (Join-Path $PSScriptRoot 'Hello.Mod.csproj'), '-c', 'Release', '-r', $RuntimeIdentifier, '-o', $published)
if ($ManagedOnly) { $publish += @('-p:PublishAot=false', '--no-self-contained') }
if ($IncludeMonoContracts) { $publish += '-p:IncludeMonoContracts=true' }
if ($IncludeCoreClrContracts) { $publish += '-p:IncludeCoreClrContracts=true' }
if ($IncludeExternalCoreClrContracts) { $publish += '-p:IncludeExternalCoreClrContracts=true' }
if ($IncludeStandaloneContracts) { $publish += '-p:IncludeStandaloneContracts=true' }
Invoke-Dotnet ($publish + $restore)

# Compile the guests only after native publish. Stage each mod's private files independently.
foreach ($guest in 'CSharpAwards', 'VisualBasicAwards', 'FSharpAwards', 'Unsupported', 'VmSemantics', 'NativeImports', 'ForwarderGuest', 'LibraryProfileGuest', 'ExplicitGc') {
    $managed = Join-Path $work "managed/$guest"
    $guestProject = if ($guest -in 'VmSemantics', 'NativeImports', 'ForwarderGuest', 'LibraryProfileGuest', 'ExplicitGc') {
        Join-Path $repo "tests/WindEngine.Mod.Smoke/Guests/$guest"
    } else {
        Join-Path $PSScriptRoot "Guests/$guest"
    }
    Invoke-Dotnet (@('build', $guestProject, '-c', 'Release', '-o', $managed) + $restore)
    $modDir = New-Item -ItemType Directory -Path (Join-Path $published "mods/$guest") -Force
    Copy-Item -LiteralPath (Join-Path $managed "$guest.dll") -Destination $modDir
    if ($guest -eq 'LibraryProfileGuest') {
        Copy-Item -LiteralPath (Join-Path $managed 'ImmutableRules.dll') -Destination $modDir
        Copy-Item -LiteralPath (Join-Path $managed 'profile') -Destination (Join-Path $published 'game-libraries') -Recurse
    }
    if ($guest -eq 'ForwarderGuest') {
        Copy-Item -LiteralPath (Join-Path $managed 'ForwarderContract.dll') -Destination $modDir
    }
    if ($guest -eq 'CSharpAwards') {
        Copy-Item -LiteralPath (Join-Path $managed 'MathNet.Numerics.dll') -Destination $modDir
        Copy-Item -LiteralPath (Join-Path $guestProject 'MathNet-LICENSE.md') -Destination $modDir
    }
}
$referenceDir = Join-Path $work 'clr-values'
$source = Join-Path $repo 'tests/WindEngine.Mod.Smoke/Web/reference/ClrResults.cs'
Invoke-Dotnet @('build', $source, '-c', 'Release', '-o', $referenceDir)
$hostDotnet = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$referenceArgs = @((Join-Path $referenceDir 'ClrResults.dll'), (Join-Path $published 'mods/VmSemantics/VmSemantics.dll'), (Join-Path $published 'mods/clr-results.json'))
if ($IsWindows -and $RuntimeIdentifier -in 'win-x64', 'win-x86') {
    $targetBits = if ($RuntimeIdentifier -eq 'win-x86') { 32 } else { 64 }
    $referenceArgs += "$targetBits"
    if ($targetBits -ne [IntPtr]::Size * 8) {
        if ($targetBits -eq 32) {
            $runtimeRoot = if ($env:DOTNET_ROOT_X86) { $env:DOTNET_ROOT_X86 } else { ${env:ProgramFiles(x86)} + '/dotnet' }
        } else {
            $runtimeRoot = if ($env:DOTNET_ROOT_X64) { $env:DOTNET_ROOT_X64 } else { $env:ProgramW6432 + '/dotnet' }
        }
        $hostDotnet = Join-Path $runtimeRoot 'dotnet.exe'
        if (!(Test-Path -LiteralPath $hostDotnet)) { throw "The CLR reference requires the $targetBits-bit .NET runtime for $RuntimeIdentifier." }
    }
}
& $hostDotnet @referenceArgs
if ($LASTEXITCODE) { throw "CLR reference generation failed for $RuntimeIdentifier." }
$executable = Join-Path $published 'Hello.Mod'
if ($IncludeMonoContracts) {
    & (Join-Path $repo 'tests/WindEngine.Mod.Smoke/Conformance/stage-mono-contracts.ps1') -Version $Version -Destination (Join-Path $published 'mods/mono')
}
if ($IsWindows) { $executable += '.exe' }
if ($IncludeCoreClrContracts) {
    & (Join-Path $repo 'tests/WindEngine.Mod.Smoke/CoreClrContracts/verify.ps1') -Version $Version -StageDirectory (Join-Path $published 'mods/coreclr')
}
$flags = if ($ManagedOnly) { '--verify --managed' } else { '--verify' }
if ($IncludeStandaloneContracts) {
    & (Join-Path $repo 'tests/WindEngine.Mod.Smoke/StandaloneContracts/stage-player.ps1') -Version $Version -Destination (Join-Path $published 'mods/standalone')
    $flags += ' --standalone-contracts'
}
if ($IncludeMonoContracts) { $flags += ' --mono-contracts' }
if ($IncludeCoreClrContracts) { $flags += ' --coreclr-contracts' }
$start = [Diagnostics.ProcessStartInfo]::new($executable, $flags)
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
$player = [Diagnostics.Process]::Start($start)
try {
    $stdout = $player.StandardOutput.ReadToEndAsync()
    $stderr = $player.StandardError.ReadToEndAsync()
    if (!$player.WaitForExit(30000)) {
        $player.Kill()
        throw 'The mod smoke test exceeded 30 seconds.'
    }
    $playerOutput = $stdout.GetAwaiter().GetResult().TrimEnd()
    $playerErrors = $stderr.GetAwaiter().GetResult().TrimEnd()
    if ($playerOutput) { Write-Output $playerOutput }
    if ($playerErrors) { Write-Error $playerErrors -ErrorAction Continue }
    if ($player.ExitCode -ne 0) { throw "Player exited with $($player.ExitCode)." }
} finally {
    $player.Dispose()
}
if ($ManagedOnly) {
    $runner = Join-Path $repo 'tests/WindEngine.Mod.Smoke/DifferentialRunner/DifferentialRunner.csproj'
    $reference = Join-Path $work 'clr-reference'
    Invoke-Dotnet (@('build', $runner, '-c', 'Release', '-o', $reference) + $restore)
    Invoke-Dotnet @((Join-Path $reference 'DifferentialRunner.dll'), (Join-Path $published 'mods'))
}
if ($IncludeExternalCoreClrContracts) {
    & (Join-Path $repo 'tests/WindEngine.Mod.Smoke/NativeCoreClrContracts/verify.ps1') -ProfileGate -ManagedOnly:$ManagedOnly -RuntimeIdentifier $RuntimeIdentifier -PlayerDirectory $published -OutputDirectory (Join-Path $work 'external-coreclr')
}
Write-Output "Published player and mods: $published"
