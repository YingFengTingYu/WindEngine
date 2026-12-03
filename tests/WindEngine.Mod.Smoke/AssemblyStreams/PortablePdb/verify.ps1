param([string]$OutputDirectory, [string]$WindRunner)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/assembly-streams-portable-pdb' }
$output = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)).FullName
$files = [IO.Directory]::CreateDirectory((Join-Path $output 'files')).FullName
$sdk = Join-Path $output 'sdk'
$fixture = Join-Path $PSScriptRoot 'Fixture/Fixture.csproj'
dotnet build $fixture --artifacts-path $sdk -c Release -m:1 --nologo -v:q -o $files
if ($LASTEXITCODE) { throw 'Building the symbol fixture failed.' }
dotnet build $fixture -p:AssemblyName=Other -p:DefineConstants=OTHER_SYMBOLS --artifacts-path (Join-Path $output 'other-sdk') -c Release -m:1 --nologo -v:q -o (Join-Path $output 'other')
if ($LASTEXITCODE) { throw 'Building the different portable PDB failed.' }
Copy-Item -LiteralPath (Join-Path $output 'other/Other.pdb') -Destination (Join-Path $files 'Other.pdb')
[IO.File]::WriteAllBytes((Join-Path $files 'damaged.pdb'), [byte[]](1,2,3))
dotnet build (Join-Path $PSScriptRoot 'Guest/Guest.csproj') --artifacts-path $sdk -c Release -m:1 --nologo -v:q
if ($LASTEXITCODE) { throw 'Building the guest failed.' }
if (!$WindRunner) {
    dotnet build (Join-Path $PSScriptRoot '../../CoreClrOracle/WindRunner.csproj') --artifacts-path $sdk -c Release -m:1 --nologo -v:q
    if ($LASTEXITCODE) { throw 'Building the Wind runner failed.' }
    $WindRunner = Join-Path $sdk 'bin/WindRunner/release/WindRunner.dll'
}
$guest = Join-Path $sdk 'bin/Guest/release/Guest.dll'
$runner = (Resolve-Path -LiteralPath $WindRunner).Path
$archives = Join-Path $repo 'artifacts/coreclr-contracts/archives'
$leanrun = Join-Path $archives 'coreclr-runner/bin/leanrun.exe'
$bcl = Join-Path $archives 'leanclr-9a8ce810b75da72cc0c0e55c2c21480f9287c64c/out/net10-runtime-win-x64/runtimes/win-x64/lib/net10.0'
$cases = [ordered]@{}
Push-Location $files
try {
    foreach ($mode in @('Matching','Missing','Damaged','Mismatched','DuplicateKeeps','DuplicateAdds')) {
        dotnet $guest $mode *> (Join-Path $output "$mode.desktop.log")
        if ($LASTEXITCODE) { throw "Desktop failed in $mode." }
        & $leanrun -l (Split-Path $guest) -l $bcl -e "SymbolGuest::$mode" Guest *> (Join-Path $output "$mode.upstream.log")
        if ($LASTEXITCODE) { throw "Upstream failed in $mode." }
        dotnet $runner $guest SymbolGuest $mode streams --resource Fixture.dll --resource Fixture.pdb --resource damaged.pdb --resource Other.pdb *> (Join-Path $output "$mode.wind.log")
        if ($LASTEXITCODE) { throw "Wind failed in $mode." }
        $cases[$mode] = [ordered]@{desktop=(Get-Content (Join-Path $output "$mode.desktop.log") -TotalCount 1);
            upstream=(Get-Content (Join-Path $output "$mode.upstream.log") -TotalCount 1);wind=(Get-Content (Join-Path $output "$mode.wind.log") -TotalCount 1)}
    }
} finally { Pop-Location }
$cases | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $output 'observations.json') -Encoding utf8
[ordered]@{windSha256=(Get-FileHash (Join-Path (Split-Path $runner) 'WindEngine.Mod.DotNet.dll')).Hash;
    guestSha256=(Get-FileHash $guest).Hash; cliSha256=(Get-FileHash $leanrun).Hash;
    fixtureSha256=(Get-FileHash (Join-Path $files 'Fixture.dll')).Hash;matchingPdbSha256=(Get-FileHash (Join-Path $files 'Fixture.pdb')).Hash;
    otherPdbSha256=(Get-FileHash (Join-Path $files 'Other.pdb')).Hash} | ConvertTo-Json | Set-Content (Join-Path $output 'hashes.json') -Encoding utf8
$plain = 'first=none/0/0; second=none/0/0; exception=none/0/0; noFileInfo=none/0/0'
$matching = $cases.Matching.desktop
if ($matching -cnotmatch '^first=SymbolCases\.cs/([1-9]\d*)/[1-9]\d*; second=SymbolCases\.cs/([1-9]\d*)/[1-9]\d*; exception=SymbolCases\.cs/[1-9]\d*/[1-9]\d*; noFileInfo=none/0/0$' -or
    $Matches[1] -eq $Matches[2]) { throw 'The desktop fixture did not distinguish its two IL offsets.' }
foreach ($runtime in @('desktop','upstream','wind')) {
    foreach ($mode in @('Matching','DuplicateKeeps')) {
        if ($cases[$mode][$runtime] -cne $matching) { throw "$runtime lost source positions in $mode." }
    }
    foreach ($mode in @('Missing','Damaged','DuplicateAdds')) {
        if ($cases[$mode][$runtime] -cne $plain) { throw "$runtime returned unexpected source in $mode." }
    }
}
if ($cases.Mismatched.wind -cne $plain -or $cases.Mismatched.desktop -ceq $matching -or
    $cases.Mismatched.desktop -ceq $plain -or $cases.Mismatched.upstream -cne $cases.Mismatched.desktop) {
    throw 'Unexpected result for the separately built PDB.'
}
$cases | ConvertTo-Json -Depth 4

$package = Join-Path $output 'package'
dotnet build (Join-Path $PSScriptRoot 'Package/Package.csproj') --artifacts-path $sdk -c Release -m:1 --nologo -v:q -o $package
if ($LASTEXITCODE) { throw 'Building the package symbol fixture failed.' }
$caller = Join-Path $package 'Package.dll'
$library = Join-Path $package 'Fixture.dll'
$sidecar = Join-Path $package 'Fixture.pdb'
$packageCases = [ordered]@{}
foreach ($mode in 'desktop','upstream','matching','absent','wrong-name','wrong-id','damaged') {
    $log = Join-Path $output "package.$mode.log"
    switch ($mode) {
        'desktop' { dotnet $caller *> $log }
        'upstream' { & $leanrun -l $package -l $bcl -e 'Program::Main' Package *> $log }
        'matching' { dotnet $runner $caller Program Main default $library $sidecar *> $log }
        'absent' { dotnet $runner $caller Program Main default $library *> $log }
        'wrong-name' { dotnet $runner $caller Program Main default $library (Join-Path $files 'Other.pdb') *> $log }
        default {
            $bad = [IO.Directory]::CreateDirectory((Join-Path $output $mode)).FullName
            $inputName = if ($mode -eq 'wrong-id') { 'Other.pdb' } else { 'damaged.pdb' }
            $renamed = Join-Path $bad 'Fixture.pdb'
            Copy-Item -LiteralPath (Join-Path $files $inputName) -Destination $renamed -Force
            dotnet $runner $caller Program Main default $library $renamed *> $log
        }
    }
    if ($LASTEXITCODE) { throw "Package symbol fixture failed in $mode. See $log" }
    $expected = if ($mode -in 'desktop','upstream','matching') { $matching } else { $plain }
    $observed = (Get-Content -LiteralPath $log -TotalCount 1)
    if ($observed -cne $expected) { throw "Wrong package symbol result in ${mode}: $observed" }
    $packageCases[$mode] = $observed
}
$packageCases | ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $output 'package-observations.json')
