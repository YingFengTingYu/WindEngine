#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string]$Runner,
    [Parameter(Mandatory)][string]$GuestSdk,
    [Parameter(Mandatory)][string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$runner = (Resolve-Path -LiteralPath $Runner).Path
$sdk = (Resolve-Path -LiteralPath $GuestSdk).Path
$output = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
. "$PSScriptRoot/../AssemblyTypes/PlayerReplay/common.ps1"
$dotnet = (Get-Command dotnet).Source
$expected = Get-Content "$PSScriptRoot/expected.json" -Raw | ConvertFrom-Json -AsHashtable
$cases = [Collections.Generic.List[object]]::new()
$failures = [Collections.Generic.List[string]]::new()
$versions = [ordered]@{'net10.0' = '10.0.15'; 'net11.0' = '11.0.0'}

foreach ($framework in $versions.Keys) {
    $stage = [IO.Directory]::CreateDirectory((Join-Path $output $framework)).FullName
    $source = Join-Path $sdk "bin/ChannelReplay/release_$framework"
    foreach ($file in 'ChannelReplay.dll','ChannelReplay.runtimeconfig.json') {
        Copy-Item -LiteralPath "$source/$file" -Destination $stage
    }
    $guest = Join-Path $stage 'ChannelReplay.dll'
    $guestHash = Get-ReplayDigest $guest
    foreach ($selector in $expected.Keys) {
        $adapter = Join-Path $stage "$selector.adapter.dll"
        $log = Join-Path $stage $selector
        try {
            $reference = Invoke-ReplayProcess $dotnet @('--fx-version', $versions[$framework], $guest, $selector) $stage $log
            $stdout = [IO.File]::ReadAllText("$log.stdout.log").ReplaceLineEndings("`n")
            if ($reference.exit -ne 0 -or $reference.errorText -or
                $stdout -cne (($expected[$selector] -join "`n") + "`n")) {
                throw "Desktop output differs from expected.json. See $log.stdout.log and $log.stderr.log."
            }
            $generated = Invoke-ReplayProcess $dotnet @($runner, '--emit-adapter', $guest, 'ChannelReplay', $selector, $adapter) $stage "$log.adapter"
            if ($generated.exit -ne 0 -or $generated.errorText) { throw "Adapter emission failed. See $log.adapter.stderr.log." }
            $cases.Add([ordered]@{
                framework = $framework
                selector = $selector
                guest = [ordered]@{file = "$framework/ChannelReplay.dll"; sha256 = $guestHash}
                adapter = [ordered]@{file = "$framework/$selector.adapter.dll"; sha256 = Get-ReplayDigest $adapter}
                expected = [ordered]@{file = "$framework/$selector.stdout.log"; sha256 = Get-ReplayDigest "$log.stdout.log"}
            })
        }
        catch {
            $failures.Add("$framework/$selector $($_.Exception.Message)")
        }
    }
}
[ordered]@{desktopRuntime = $versions; cases = @($cases.ToArray()); failures = @($failures.ToArray())} |
    ConvertTo-Json -Depth 7 | Set-Content -LiteralPath (Join-Path $output 'manifest.json')
if ($failures.Count) { throw "Staging failed for $($failures.Count) selector(s). See $output/manifest.json." }
$cases | ForEach-Object { "$($_.framework)/$($_.selector)`t$($_.guest.file)`t$($_.adapter.file)`tdefault`t$($_.expected.file)" } |
    Set-Content -LiteralPath (Join-Path $output 'cases.tsv')
Write-Output "Staged $($cases.Count) desktop observations and guest adapters in $output."
