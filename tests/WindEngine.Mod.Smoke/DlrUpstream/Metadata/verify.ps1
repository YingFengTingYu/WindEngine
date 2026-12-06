#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string] $DlrSource,
    [Parameter(Mandatory)][string] $Runner,
    [string] $OutputDirectory = "$PSScriptRoot/../../../../artifacts/dlr-next/metadata",
    [string] $ProbePlayer
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$out = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$upstream = (Resolve-Path -LiteralPath $DlrSource).Path
$file = Join-Path $upstream 'Tests/Metadata/UnitTests.cs'
$normalized = [IO.File]::ReadAllText($file).Replace("`r`n", "`n")
$digest = [Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($normalized))
if ([Convert]::ToHexString($digest) -cne 'B45B44F6C4680D9B42C4CED9CE8924AE35EEC06519B93CF4AA0CDC452E469862') {
    throw 'Expected UnitTests.cs from DLR v1.3.5.'
}
$caseNames = [Collections.Generic.List[string]]::new()
$arguments = [Collections.Generic.List[string]]::new()
$methods = [Collections.Generic.List[string]]::new()
foreach ($line in Get-Content -LiteralPath $file) {
    if ($line -match '^\s*\[TestCase\((.*)\)\]') { $arguments.Add($Matches[1]); continue }
    if ($line -notmatch '^\s*public unsafe void (Test\w+)\(') { continue }
    $name = $Matches[1]
    if (!$arguments.Count) { $arguments.Add('') }
    $caseNames.Add($name)
    $methods.Add("public static void $name() { var test = new Metadata.UnitTests();")
    foreach ($row in $arguments) { $methods.Add("test.$name($row);") }
    $methods.Add("Console.WriteLine(`"$name passed $($arguments.Count)`"); }")
    $arguments.Clear()
}
if ($caseNames.Count -ne 6) { throw 'Expected the six test methods from DLR 1.3.5.' }
$branches = $caseNames | ForEach-Object { "case nameof($_): $_(); break;" }
$source = @("using System;", "public static class MetadataCases {", $methods,
    "public static void Main(string[] args) { switch (args[0]) {", $branches,
    "default: throw new ArgumentException(); } } }")
$generated = Join-Path $out 'MetadataCases.cs'
$source | ForEach-Object { $_ } | Set-Content -LiteralPath $generated
$sdk = Join-Path $out 'desktop'
dotnet build "$PSScriptRoot/Metadata.csproj" -c Release --artifacts-path $sdk "-p:DlrSource=$upstream" `
    "-p:MetadataCasesFile=$generated" --nologo -v:q
$bin = Join-Path $sdk 'bin/Metadata/release'
foreach ($name in $caseNames) {
    & dotnet "$bin/Metadata.dll" $name | Set-Content "$out/$name.nunit.stdout.log"
}
$sdk = Join-Path $out 'guest'
dotnet build "$PSScriptRoot/Metadata.csproj" -c Release --artifacts-path $sdk "-p:DlrSource=$upstream" `
    "-p:MetadataCasesFile=$generated" -p:UseGuestAssertions=true --nologo -v:q
$bin = Join-Path $sdk 'bin/Metadata/release'
& "$PSScriptRoot/../../CoreClrOracle/compare-guest.ps1" -Guest "$bin/Metadata.dll" -GuestType MetadataCases `
    -Runner $Runner -OutputDirectory "$out/comparison" -Cases $caseNames `
    -Dependencies "$bin/Microsoft.Scripting.Metadata.dll" -WindProfile language-runtime -ProbePlayer $ProbePlayer
foreach ($name in $caseNames) {
    if ((Get-Content "$out/$name.nunit.stdout.log" -Raw) -cne (Get-Content "$out/comparison/$name.clr.stdout.log" -Raw)) {
        throw "Guest assertions differed from NUnit for $name."
    }
}
