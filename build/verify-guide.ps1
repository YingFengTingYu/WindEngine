#requires -Version 7.2
param(
    [string]$Feed = "$PSScriptRoot/../artifacts/packages",
    [string]$Work = "$PSScriptRoot/../artifacts",
    [string]$ToolHost,
    [string]$Version
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if (!$Version) {
    $Version = ([xml](Get-Content -LiteralPath "$repo/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
}
$guide = (Get-Content -LiteralPath "$repo/docs/开发指南.md" -Raw).Replace("`r`n", "`n")
function Get-LanternBlock([string]$Name) {
    $pattern = '(?ms)^<!-- lantern:' + $Name + ' -->\n```\w+\n(?<body>.*?)^```$'
    $blocks = [regex]::Matches($guide, $pattern)
    if ($blocks.Count -ne 1) { throw "Expected one Lantern example for $Name." }
    return $blocks[0].Groups['body'].Value
}
$project = Get-LanternBlock project
$program = Get-LanternBlock program
if ($ToolHost) {
    $project = $project.Replace('Include="WindEngine.Build"', "Include=""WindEngine.Build.$ToolHost""")
}
if (([xml]$project).Project.PropertyGroup.WindEngineVersion -cne $Version) {
    throw "Update the Lantern project in docs/开发指南.md to $Version."
}
# Keep the example independent of repository-wide MSBuild properties and earlier generated sources.
$root = Join-Path $Work ('guide-' + [guid]::NewGuid().ToString('N'))
$dir = Join-Path $root 'Lantern'
New-Item -ItemType Directory -Path "$dir/assets" -Force | Out-Null
foreach ($file in 'Directory.Build.props', 'Directory.Build.targets') {
    Set-Content -LiteralPath "$root/$file" -Value '<Project />' -Encoding utf8NoBOM
}
[xml]$config = Get-LanternBlock nuget
$source = $config.configuration.packageSources.add | Where-Object key -eq 'WindEngine'
if ($source.value -cne '../WindEngine/artifacts/packages') { throw 'Unexpected Lantern feed path.' }
$source.value = (Resolve-Path -LiteralPath $Feed).Path
$config.Save("$dir/NuGet.Config")
function Build-Lantern {
    Set-Content "$dir/Lantern.csproj" $project -Encoding utf8NoBOM -NoNewline
    Set-Content "$dir/Program.cs" $program -Encoding utf8NoBOM -NoNewline
    dotnet build "$dir/Lantern.csproj" -c Debug -p:NuGetAudit=false -p:WarningsAsErrors=nullable -v:q
    if ($LASTEXITCODE) { throw 'The Lantern example does not build.' }
}
Build-Lantern
Set-Content "$dir/assets/zh-CN.txt" (Get-LanternBlock language) -Encoding utf8NoBOM -NoNewline
Set-Content "$dir/assets/game.pack.json" (Get-LanternBlock pack) -Encoding utf8NoBOM -NoNewline
$project = $project.Replace('</ItemGroup>', (Get-LanternBlock resource) + '</ItemGroup>')
$anchor = 'label = Fonts.Create(24);'
if (!$program.Contains($anchor)) { throw 'Update the OnInitialize insertion point.' }
$program = $program.Replace($anchor, (Get-LanternBlock initialize) + $anchor)
$hint = '"使用左右方向键移动，Esc 退出"'
$translation = 'Localization.Translate("MOVE_HINT")'
if (!$program.Contains($hint) -or !$guide.Contains($translation)) { throw 'Update the Lantern translation example.' }
$program = $program.Replace($hint, $translation)
Build-Lantern
& "$PSScriptRoot/verify-resolved-packages.ps1" -Assets "$dir/obj/project.assets.json"
$output = "$dir/bin/Debug/net10.0-windows/wind-assets"
foreach ($file in 'engine.catalog', 'Lantern.catalog') {
    if (!(Test-Path -LiteralPath "$output/$file" -PathType Leaf)) { throw "Missing $file in $output." }
}
$field = 'private Font label = null!;'
$input = 'Input.EventReceived += ReadInput;'
$dispose = 'protected override void OnDispose() => Input.EventReceived -= ReadInput;'
foreach ($anchor in $field, $input, $dispose) {
    if (!$program.Contains($anchor)) { throw "Update the Lantern insertion point for $anchor" }
}
$program = (Get-LanternBlock imports) + $program
$program = $program.Replace($field, (Get-LanternBlock field) + $field)
$program = $program.Replace($input, $input + "`n" + (Get-LanternBlock button))
$program = $program.Replace($dispose, (Get-LanternBlock dispose))
Build-Lantern
Write-Output 'PASS Lantern tutorial, including localization, generated catalogs and UI.'
