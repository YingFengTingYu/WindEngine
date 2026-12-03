#Requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$Runner,
    [string]$ReferenceDirectory,
    [string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.FullName
if (!$ReferenceDirectory) { $ReferenceDirectory = Join-Path $repo 'artifacts/mod-linked-modules/oracle' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/mod-linked-modules/player-cases' }
$out = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$runnerPath = (Resolve-Path -LiteralPath $Runner).Path
$inputImages = (Resolve-Path -LiteralPath (Join-Path $ReferenceDirectory 'net48')).Path
$refs = Get-Content -LiteralPath (Join-Path $ReferenceDirectory 'observations.json') -Raw | ConvertFrom-Json -AsHashtable
$ilasm = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/ilasm.exe'
$entries = [Collections.Generic.List[string]]::new()

function Stage-Case([string]$Label, [string]$Guest, [string]$Type, [string]$Method, [string[]]$Inputs, [string[]]$Expected) {
    $adapter = "$Label.adapter.dll"
    dotnet $runnerPath --emit-adapter $Guest $Type $Method $adapter
    if ($LASTEXITCODE) { throw "Failed to build adapter for $Label." }
    $actual = @(dotnet $runnerPath $Guest $Type $Method default @Inputs)
    if ($LASTEXITCODE -or ($actual -join "`n") -cne ($Expected -join "`n")) {
        throw "$Label differs from its Framework CLR reference. Observed $actual."
    }
    $Expected | Set-Content -LiteralPath "$Label.stdout.log" -Encoding utf8NoBOM
    $columns = @($Label, $Guest, $adapter, 'default', "$Label.stdout.log")
    foreach ($file in $Inputs) { $columns += "$file=$file" }
    $entries.Add(($columns -join "`t"))
}

Push-Location $out
try {
    foreach ($item in 'Manifest','Consumer') {
        Copy-Item -LiteralPath (Join-Path $inputImages "$item.exe") -Destination "$item.dll"
    }
    Copy-Item -LiteralPath (Join-Path $inputImages 'LinkedWidget.netmodule') -Destination .
    foreach ($case in $refs.observations.framework.GetEnumerator()) {
        if ($case.Value.exit -ne 0) { throw "Reference execution failed for $($case.Key)." }
        if ($case.Key -eq 'Consumer') {
            Stage-Case Consumer Consumer.dll Consumer LinkedCall @('Manifest.dll','LinkedWidget.netmodule') $case.Value.output
        } else {
            Stage-Case $case.Key Manifest.dll Fixture.Manifest $case.Key @('LinkedWidget.netmodule') $case.Value.output
        }
    }

    foreach ($build in @(
        @{ Source = 'Awards'; Image = 'Awards.netmodule'; Kind = '/dll' },
        @{ Source = 'LinkedEntry'; Image = 'LinkedEntry.exe'; Kind = '/exe' },
        @{ Source = 'InspectEntry'; Image = 'InspectEntry.exe'; Kind = '/exe' }
    )) {
        & $ilasm /nologo /quiet $build.Kind "/output:$($build.Image)" (Join-Path $PSScriptRoot "EntryPoint/$($build.Source).il")
        if ($LASTEXITCODE) { throw "ILAsm failed for $($build.Image)." }
    }
    $direct = @(./LinkedEntry.exe)
    if ($LASTEXITCODE -or ($direct -join "`n") -cne 'reward:42') { throw 'Framework CLR failed to run the linked entry point.' }
    $inspection = @(./InspectEntry.exe)
    if ($LASTEXITCODE -or ($inspection -join "`n") -cne "Play`nAwards.netmodule`nreward:42") { throw 'Unexpected reflected entry point.' }
    Copy-Item LinkedEntry.exe LinkedEntry.dll
    Stage-Case FileEntry LinkedEntry.dll Inspect Check @('Awards.netmodule') $inspection

    & "$PSScriptRoot/Globals/verify.ps1" -OutputDirectory $out -Runner $runnerPath
    $globals = @(./GlobalMain.exe)
    if ($LASTEXITCODE) { throw 'Framework CLR failed to execute the linked globals.' }
    Stage-Case LinkedGlobals GlobalMain.dll Probe Execute @('GlobalPart.netmodule','GlobalSibling.netmodule') $globals
    $entries | Set-Content -LiteralPath 'cases.tsv' -Encoding utf8NoBOM
} finally { Pop-Location }
Write-Output "$($entries.Count) linked cases matched Framework CLR. Staged under $out."
